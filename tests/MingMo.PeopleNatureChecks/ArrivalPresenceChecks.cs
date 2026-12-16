using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class ArrivalPresenceChecks
{
    private const string Region = "middle_yangtze", Ticket = "fixture:arrival", Group = "fixture:stable-arrival-group";

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static void Reject(Action read)
    {
        try { read(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Invalid or repeated attribution was accepted.");
    }

    internal static void Run()
    {
        // These authored ledgers keep every physical value and the same
        // credential margins. Only the independent exit attribution changes.
        foreach (bool knownQualification in new[] { false, true })
        {
            var state = Case(knownQualification);
            var landed = ResidentArrivalPresence.Read(state, Ticket, 7)!;
            var anonymous = ResidentArrivalPresence.Read(state, Ticket, 8)!;
            Check(landed.Group == Group && landed.Lower == 10 && landed.Upper == 10 &&
                  anonymous.Lower == 6 && anonymous.Upper == 10 && anonymous.DirectedDepartures == 0,
                  "Anonymous deaths and exits cannot reconstruct the old cohort.");
            Check(anonymous.HistoricalQualification["qualification_unknown"] == (knownQualification ? 8 : 10),
                "Unknown qualification or original certified share changed in a later read.");
            var later = state.Batches[8];
            var attribution = new Fact { Topic = ResidentArrivalPresence.DirectedDepartureTopic, Subject = Group,
                Basis = "fixture:directed-exit" };
            attribution.Text["region"] = Region;
            attribution.Text["ticket"] = Ticket;
            attribution.Text["outbound_flow"] = "fixture:out";
            attribution.Numbers["day"] = 240;
            attribution.Numbers["month"] = 8;
            attribution.Numbers["people"] = 2;
            attribution.Refs.AddRange(new[] { Ticket, "fixture:out" });
            later.Facts[ResidentArrivalPresence.DirectedDepartureTopic] = new List<Fact> { attribution };
            var directed = ResidentArrivalPresence.Read(state, Ticket, 8)!;
            Check(directed.Group == Group && directed.Ticket == Ticket && directed.HistoricalArrivals == 10 &&
                directed.Lower == 6 && directed.Upper == 8 && directed.DirectedDepartures == 2,
                "Only attribution for this exact ticket should reduce its possible remaining upper bound.");
            var bulk = ResidentArrivalPresence.ReadMany(state, new[] { Ticket, Ticket }, 8);
            Check(bulk.Count == 1 && bulk[Ticket].Group == Group && bulk[Ticket].Upper == directed.Upper,
                "Reading a repeated ticket doubled the reported sources.");
            later.Facts[ResidentArrivalPresence.DirectedDepartureTopic].Add(attribution);
            Reject(() => ResidentArrivalPresence.Read(state, Ticket, 8));
            later.Facts[ResidentArrivalPresence.DirectedDepartureTopic].RemoveAt(1);
            attribution.Numbers["people"] = 4;
            Reject(() => ResidentArrivalPresence.Read(state, Ticket, 8));
            attribution.Numbers["people"] = 2;
            attribution.Subject = "fixture:another-group";
            Reject(() => ResidentArrivalPresence.Read(state, Ticket, 8));
            attribution.Subject = Group;
            state.Batches[7].Facts[ResidentArrivalPresence.ArrivalGroupTopic].Add(
                state.Batches[7].Facts[ResidentArrivalPresence.ArrivalGroupTopic].Single());
            Check(ResidentArrivalPresence.Read(state, Ticket, 8) == null,
                "Duplicating an original arrival receipt must not register a second cohort.");
            Console.WriteLine($"Same closing residents 31, historical arrived 10, original qualification " +
                $"{(knownQualification ? "2 known / 8 unknown" : "10 unknown")}. At arrival 10..10; " +
                $"anonymous death 1 / exits 3 -> {anonymous.Lower}..{anonymous.Upper}; " +
                $"2 of the same exits linked to own ticket -> {directed.Lower}..{directed.Upper}.");
        }

        var replaced = Case(false);
        var sameMonthNewcomers = replaced.FlowPools["fixture:new-unrelated"];
        Check(sameMonthNewcomers.Status == "settled" && sameMonthNewcomers.People == 4,
            "The original same-month new arrivals are required.");
        replaced.Batches[8].OpeningBalances[Region].People = 10;
        replaced.Batches[8].Regions[Region].Births = 0;
        replaced.Batches[8].Facts["environment"].Single().Numbers["births"] = 0;
        replaced.FlowPools["fixture:out"].People = 9;
        var afterReplacement = ResidentArrivalPresence.Read(replaced, Ticket, 8)!;
        Check(afterReplacement.Lower == 0 && afterReplacement.Upper == 0,
            "A fully cleared population was recredited when unrelated people arrived.");
        Console.WriteLine("Ten on site before the cutoff, one death and nine departures; four newcomers settled later. Old-ticket presence 0..0.");
    }

    internal static WorldState Case(bool knownQualification)
    {
        var state = new WorldState { Month = 8 };
        var first = new Batch { Id = "fixture:post", Month = 6, CutoffExclusive = 180 };
        var arrival = new Batch { Id = "fixture:settle", Month = 7, CutoffExclusive = 210 };
        var next = new Batch { Id = "fixture:later", Month = 8, CutoffExclusive = 240 };
        state.Batches.Add(6, first);
        state.Batches.Add(7, arrival);
        state.Batches.Add(8, next);
        void AddFlow(Batch posted, Batch? settled, string id, string origin, string destination, long people)
        {
            var flow = new FlowPool { Id = id, BatchId = posted.Id, Kind = "migration", Origin = origin,
                Destination = destination, People = people, StartMonth = posted.Month, DueMonth = posted.Month + 1,
                SettledMonth = settled?.Month ?? 0, Status = settled == null ? "in_transit" : "settled" };
            state.FlowPools.Add(id, flow);
            posted.PostedFlows.Add(id);
            settled?.SettledFlows.Add(id);
        }
        AddFlow(first, arrival, Ticket, "central_plains", Region, 10);
        if (knownQualification)
        {
            state.FlowPools[Ticket].PeopleGroups["qualified"] = 2;
            state.FlowPools[Ticket].PeopleGroups["qualification_unknown"] = 8;
        }
        AddFlow(arrival, next, "fixture:new-unrelated", "nanjing", Region, 4);
        AddFlow(next, null, "fixture:out", Region, "western_lands", 3);
        var group = new Fact { Topic = ResidentArrivalPresence.ArrivalGroupTopic, Subject = Region, Basis = Group };
        group.Text["ticket"] = Ticket;
        group.Text["origin"] = "central_plains";
        group.Numbers["arrival_month"] = 7;
        group.Numbers["day"] = 210;
        group.Numbers["people"] = 10;
        group.Refs.Add(Ticket);
        arrival.Facts[ResidentArrivalPresence.ArrivalGroupTopic] = new List<Fact> { group };

        next.OpeningBalances[Region] = new Account { People = 30 };
        next.Regions[Region] = new RegionSettlement { Births = 1, Deaths = 1 };
        var environment = new Fact { Topic = "region_environment_settled", Subject = Region };
        environment.Numbers["month"] = 8;
        environment.Numbers["day"] = 240;
        environment.Numbers["births"] = 1;
        environment.Numbers["deaths"] = 1;
        next.Facts["environment"] = new List<Fact> { environment };
        return state;
    }
}
