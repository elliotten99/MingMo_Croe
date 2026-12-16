using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class ArrivalJointPresenceChecks
{
    private const string Region = "middle_yangtze", A = "fixture:a", B = "fixture:b", Later = "fixture:later";

    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    internal static void Run()
    {
        var all = Case(thirdCanBeAffected: false);
        var onlyTwo = ResidentArrivalPresence.ReadJoint(all, new[] { A, B }, 8)!;
        var reverse = ResidentArrivalPresence.ReadJoint(all, new[] { B, A, A }, 8)!;
        Check(onlyTwo.Lower == 17 && onlyTwo.Upper == 17 && reverse.Lower == 17 && reverse.Upper == 17 &&
            onlyTwo.Members.Keys.SequenceEqual(reverse.Members.Keys) && reverse.Members.Count == 2,
            "One anonymous loss was counted more than once, or input order changed the count.");
        Check(onlyTwo.Members.Values.All(member =>
                member.Lower == 8 && member.Upper == 9 &&
                member.HistoricalQualification["qualification_unknown"] == 9),
            "A ticket was treated as certainly retaining its ninth person or having a known qualification.");
        var legalPairs = (from a in Enumerable.Range(8, 2) from b in Enumerable.Range(8, 2)
            where a + b >= onlyTwo.Lower && a + b <= onlyTwo.Upper select (a, b)).ToArray();
        Check(legalPairs.SequenceEqual(new[] { (8, 9), (9, 8) }),
            "The shared constraint admitted the impossible 8+8 or 9+9.");

        var third = Case(thirdCanBeAffected: true);
        var thoseTwo = ResidentArrivalPresence.ReadJoint(third, new[] { A, B }, 8)!;
        Check(thoseTwo.Lower == 17 && thoseTwo.Upper == 18 &&
            thoseTwo.Members.Values.All(member => member.Lower == 8 && member.Upper == 9),
            "The possible loss in the third cohort was assigned to one of the first two without evidence.");

        CheckSharedCapacity(onlyTwo, thoseTwo);

        var afterLaterLoss = ResidentArrivalPresence.ReadJoint(all, new[] { A, B }, 9)!;
        Check(afterLaterLoss.Lower == 16 && afterLaterLoss.Upper == 17 &&
            ResidentArrivalPresence.Read(all, Later, 9) != null &&
            ResidentArrivalPresence.ReadJoint(all, new[] { A, Later }, 9) == null,
            "Later arrivals filled the old group or were merged across different original cutoffs.");

        Console.WriteLine("Two actual concurrent tickets of 9, one certainly in their union departed: each 8..9, jointly 17..17, pairs (8,9)/(9,8).");
        Console.WriteLine("With one third-cohort resident able to suffer the same anonymous exit: the selected two together 17..18.");
        Console.WriteLine("A later arrival of 4 cannot refill either old ticket; after another anonymous death: 16..17. Reverse / duplicate reads unchanged; mixed cutoffs refused.");
    }

    private static void CheckSharedCapacity(ResidentArrivalJointPresence onlyTwo,
        ResidentArrivalJointPresence thirdCanBeAffected)
    {
        const long capacity = 18;
        const string role = "same verified activity";
        long Reservable(ResidentArrivalJointPresence basis, IReadOnlyDictionary<string,string> currentEligibility)
        {
            if (!basis.Members.Keys.All(ticket => currentEligibility.TryGetValue(ticket, out var activity) &&
                activity == role)) return 0;
            return Math.Min(capacity, basis.Lower);
        }

        // Independent synthetic present eligibility for this particular
        // activity. Unknown historical qualification never supplies it.
        var eligibility = new Dictionary<string,string> { [A] = role, [B] = role };
        Check(Reservable(onlyTwo, new Dictionary<string,string>()) == 0,
            "Matching unknown labels were used to prove interchangeable qualifications.");
        Check(Reservable(onlyTwo, eligibility) == 17 && Reservable(thirdCanBeAffected, eligibility) == 17 &&
            thirdCanBeAffected.Upper == 18, "A possible eighteenth member was treated as safe to reserve.");

        var assigned = new Dictionary<string,long> { [A] = 8, [B] = 8 };
        Check(assigned.All(entry => entry.Value <= onlyTwo.Members[entry.Key].Lower),
            "A dedicated reservation exceeded the proved count for its own ticket.");
        long reserved = assigned.Values.Sum();
        long commonUnassigned = Reservable(onlyTwo, eligibility) - reserved;
        Check(commonUnassigned == 1 && assigned.All(entry => entry.Value + commonUnassigned > onlyTwo.Members[entry.Key].Lower),
            "The anonymous joint capacity was silently assigned to a specific ninth member.");
        Console.WriteLine("Synthetic same current eligibility and 18 actual capacity: reserve 17 as a pool; after 8 each, one remains jointly available (no named ticket). With a third cohort, 18 is only possible.");
    }

    internal static WorldState Case(bool thirdCanBeAffected, long secondPeople = 9)
    {
        var state = new WorldState { Month = 9, Day = 270 };
        for (int month = 6; month <= 9; month++)
            state.Batches[month] = new Batch { Month = month, Id = $"fixture:cut:{month}", CutoffExclusive = month * 30 };

        void Arrive(string id, int arrival, long people, string origin)
        {
            var posted = state.Batches[arrival - 1];
            var received = state.Batches[arrival];
            state.FlowPools[id] = new FlowPool { Id = id, BatchId = posted.Id, Origin = origin,
                Destination = Region, Kind = "migration", Status = "settled", StartMonth = arrival - 1,
                DueMonth = arrival, SettledMonth = arrival, People = people };
            posted.PostedFlows.Add(id);
            received.SettledFlows.Add(id);
            var group = new Fact { Topic = ResidentArrivalPresence.ArrivalGroupTopic,
                Subject = Region, Basis = id + ":group" };
            group.Text["ticket"] = id;
            group.Text["origin"] = origin;
            group.Numbers["arrival_month"] = arrival;
            group.Numbers["day"] = arrival * 30;
            group.Numbers["people"] = people;
            group.Refs.Add(id);
            if (!received.Facts.TryGetValue(ResidentArrivalPresence.ArrivalGroupTopic, out var records))
                received.Facts[ResidentArrivalPresence.ArrivalGroupTopic] = records = new List<Fact>();
            records.Add(group);
        }

        Arrive(A, 7, 9, "central_plains");
        Arrive(B, 7, secondPeople, "nanjing");
        if (thirdCanBeAffected) Arrive("fixture:other", 7, 1, "southeast");
        Arrive(Later, 8, 4, "songjiang");

        var before = state.Batches[8];
        state.FlowPools["fixture:anonymous-departure"] = new FlowPool {
            Id = "fixture:anonymous-departure", BatchId = before.Id, StartMonth = 8, DueMonth = 10,
            Kind = "migration", Origin = Region, Destination = "sichuan", Status = "in_transit", People = 1
        };
        before.PostedFlows.Add("fixture:anonymous-departure");

        void Vital(int month, long people, long deaths)
        {
            var batch = state.Batches[month];
            batch.OpeningBalances[Region] = new Account { People = people };
            batch.Regions[Region] = new RegionSettlement { Births = 0, Deaths = deaths };
            var fact = new Fact { Topic = "region_environment_settled", Subject = Region };
            fact.Numbers["month"] = month;
            fact.Numbers["day"] = month * 30;
            fact.Numbers["births"] = 0;
            fact.Numbers["deaths"] = deaths;
            batch.Facts["environment"] = new List<Fact> { fact };
        }
        long opening = 9 + secondPeople + (thirdCanBeAffected ? 1 : 0);
        Vital(8, opening, 0);
        Vital(9, opening - 1 + 4, 1);
        return state;
    }
}
