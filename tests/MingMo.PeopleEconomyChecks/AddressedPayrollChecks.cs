using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using MingMo.Core;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.Livelihood;
using MingMo.Core.People.Nature;

internal static class AddressedPayrollChecks
{
    const string Region = "southeast", Employer = "private:southeast:port_merchants";
    const string Task = "cotton_spinning", Business = "controlled/p10/spinning/1";

    static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
    }

    static WorldOptions Options()
    {
        var options = new WorldOptions { StartYear = 1644, Seed = 0, HistoryEnabled = false };
        foreach (var key in new[] { "building_assets", "outcome_feedback", "cabinet_opportunity", "repair_procurement",
            "private_employment", "earned_livelihood", "qualification_transport" })
            options.Parameters[key] = new Record { Numbers = { ["enabled"] = 1 } };
        options.Parameters["repair_procurement"].Text["mode"] = "purchase";
        options.Parameters["building_assets"].Numbers["local_crowding_new_build"] = 1;
        options.Parameters["building_assets"].Numbers["marginal_local_use"] = 1;
        options.Parameters["building_assets"].Numbers["defer_uncommitted_granary"] = 1;
        options.Parameters["building_assets"].Numbers["reconfirm_expired_project"] = 1;
        return options;
    }

    static (Fact offer, Fact standing, Observation delivered) Terms(
        string workRegion, string holder, string employer, Batch cutoff, ResidentArrivalPresence arrival)
    {
        string address = "group:" + holder;
        var offer = new Fact { Topic = AddressedWorkOffer.Topic, Subject = workRegion, Basis = "controlled/p10/offer" };
        offer.Text["business_key"] = Business;
        offer.Text["payer"] = employer;
        offer.Text["recipient"] = holder;
        offer.Text["task"] = Task;
        offer.Text["authority"] = "controlled/p10/workshop-permission";
        offer.Refs.Add(offer.S("authority"));
        offer.Numbers["as_of"] = cutoff.Month - 1;
        offer.Numbers["valid_until"] = cutoff.Month + 1;
        offer.Numbers["hours"] = 1; offer.Numbers["spendable"] = 1; offer.Numbers["unit_wage"] = 1;
        var standing = new Fact { Topic = AddressedWorkOffer.StandingTopic, Subject = workRegion,
            Basis = "controlled/p10/work-pay-right" };
        standing.Text["recipient"] = holder;
        standing.Text["address"] = address;
        standing.Text["task"] = Task;
        standing.Text["authority"] = "controlled/p10/receives-own-wage";
        standing.Refs.Add(standing.S("authority"));
        standing.Numbers["as_of"] = cutoff.Month;
        standing.Numbers["valid_until"] = cutoff.Month + 1;
        standing.Numbers["available_hours"] = 1;
        if (arrival != null)
        {
            standing.Text["ticket"] = arrival.Ticket;
            standing.Text["arrival_group"] = arrival.Group;
            standing.Text["read_cutoff"] = arrival.Cutoff;
            standing.Refs.AddRange(new[] { arrival.Ticket, arrival.Group, arrival.Cutoff });
        }
        var note = new Observation { Id = "controlled/p10/work-received", Status = "received", Topic = offer.Topic,
            Recipient = address, Source = employer, SourceMonth = cutoff.Month - 1, ReceivedMonth = cutoff.Month };
        foreach (string key in new[] { "as_of", "valid_until", "hours", "unit_wage" })
            note.Values.Numbers[key] = offer.N(key);
        foreach (string key in new[] { "business_key", "payer", "recipient", "task" })
            note.Values.Text[key] = offer.S(key);
        note.Values.Text["offer"] = offer.Basis; note.Values.Text["region"] = workRegion;
        note.Values.Refs.Add(offer.Basis);
        return (offer,standing,note);
    }

    static PersonActionIntent Choose(AddressedWorkOffer job, Batch cutoff)
    {
        var cut = new DecisionReadPoint("controlled-p10", cutoff.Id, cutoff.Month, cutoff.CutoffExclusive, DecisionReadPhase.DayClosed);
        var original = job.Notice;
        var note = new CommittedDecisionNotice(cut, new DecisionNotice {
            Id = original.Id, Topic = original.Topic, Source = original.Source, Recipient = original.Recipient,
            SubjectId = job.OfferId, ReferenceId = job.BusinessKey, Status = original.Status,
            SentDay = original.SourceMonth * 30, ReceivedDay = original.ReceivedMonth * 30,
            ThroughDay = checked((int)(job.ValidThroughMonth * 30))
        });
        var actor = new PersonDecisionContext {
            ActorId = job.Holder, Address = original.Recipient, ActorKind = DecisionActorKind.Group,
            Resolution = "controlled-p10", Day = cut.Day, Health = new HealthDecisionInput { PerceivedWorkHours = 1 }
        };
        var option = new DecisionOpportunity {
            Action = WageWorkDecision.RequestAction, Approach = "new_paid_work", Id = job.OfferId,
            BusinessKey = job.BusinessKey, TargetId = job.Payer, PlaceId = job.Region, WorkHours = 1,
            FromDay = cut.Day, ThroughDay = checked((int)(job.ValidThroughMonth * 30)), Utility = 1,
            RequiredNoticeId = original.Id, NoticeTopic = original.Topic, NoticeSource = original.Source,
            NoticeSubjectId = job.OfferId, NoticeReferenceId = job.BusinessKey
        };
        return WageWorkDecision.Select(actor,cut,job.Holder,1,new[] { option },
            Array.Empty<DecisionReadPoint>(),new[] { note },Array.Empty<string>()).Intent;
    }

    static Fact Work(AddressedPayrollReservation shift, long units)
    {
        var f = new Fact { Topic = AddressedPayroll.PaidWorkTopic, Subject = shift.Region, Basis = "controlled/p10/posted-industry-work" };
        f.Text["payer"] = shift.Employer; f.Text["recipient"] = shift.Worker;
        f.Text["business_key"] = shift.Business; f.Text["intent"] = shift.Intent;
        f.Numbers["as_of"] = shift.Month; f.Numbers["worked_hours"] = units;
        f.Numbers["fiber_used"] = units; f.Numbers["output_units"] = units;
        f.Refs.Add(shift.Offer);
        return f;
    }

    static object OrdinaryWindows(WorldState state, Opening opening)
    {
        var merchantIds = opening.PrivateHolders.Values.Where(h => h.Role == "port_merchants")
            .OrderBy(h => h.Id,StringComparer.Ordinal).ToArray();
        var months = new[] { 7,12,16,17,18 };
        return months.Select(month => {
            var b = state.Batches[month];
            var end = state.Batches.TryGetValue(month + 1,out var next) ? next.OpeningBalances : state.Accounts;
            var facts = b.Facts.TryGetValue("settlement",out var journal) ? journal.ToArray() : Array.Empty<Fact>();
            return new
            {
                month, b.Year, b.MonthOfYear, b.Id,
                places = opening.Regions.Keys.Select(region => {
                    var current = b.OpeningBalances[region];
                    var closing = end[region];
                    b.Industry.TryGetValue(region,out var industry);
                    return new {
                        region, startingRegionalFiber = current.Fiber, closingRegionalFiber = closing.Fiber,
                        startingRegionalSilver = current.Silver, closingRegionalSilver = closing.Silver,
                        frames = opening.Regions[region].N("textile_frames"),
                        nonfarm = b.Regions[region].NonfarmWorkers,
                        labor = b.Facts["environment"].Where(f => f.Topic == "private_wage_labor_available" &&
                            f.Subject == region).ToArray(),
                        industry, arrivals = b.SettledFlows.Select(id => state.FlowPools[id])
                            .Where(f => f.Kind == "migration" && f.Destination == region).ToArray(),
                        wages = facts.Where(f => f.Topic == "private_wage_settled" && f.Subject == region).ToArray(),
                        merchants = merchantIds.Where(h => h.Region == region).Select(h => new {
                            holder = h.Id, h.Role, openingFiber = b.OpeningBalances[h.Id].Fiber,
                            closingFiber = end[h.Id].Fiber, closingSilver = end[h.Id].Silver,
                            margins = facts.Where(f => f.Topic == "commodity_margin_settled" && f.Subject == h.Id).ToArray(),
                            operatingSources = end[h.Id].Numbers.Where(n => n.Key.StartsWith("commercial_proceeds/",
                                StringComparison.Ordinal)).ToArray()
                        }).ToArray()
                    };
                }).ToArray(),
                postedAtCut = state.SignalPools.Values.Where(n => n.SourceMonth == month &&
                    (n.Topic == AddressedWorkOffer.Topic || n.Topic == "fiber_offer" ||
                    n.Topic == "merchant_payment_received")).ToArray(),
                receivedAtCut = b.ReachedStatistics.Select(id => state.SignalPools[id])
                    .Where(n => n.Topic == AddressedWorkOffer.Topic || n.Topic == "fiber_offer" ||
                        n.Topic == "merchant_payment_received" || n.Topic == "fiber_paid" ||
                        n.Topic == "worker_food_offer" || n.Topic == "worker_food_outcome" ||
                        n.Topic == "wage_group_food_outcome").ToArray(),
                food = facts.Where(f => f.Topic == "worker_food_purchased" || f.Topic == "worker_food_consumed")
                    .ToArray()
            };
        }).ToArray();
    }

    internal static void Run(string directory)
    {
        var options = Options();
        var opening = Geography.Create(options);
        var world = Game.Open(options);
        world.AdvanceTo(540);
        var ordinary = world.State;
        var cash = ordinary.Accounts[Employer];
        var returns = ordinary.Batches.Values.SelectMany(b => b.Facts.TryGetValue("settlement", out var rows)
            ? rows.AsEnumerable() : Array.Empty<Fact>()).Where(f => f.Topic == "commodity_margin_settled" && f.Subject == Employer).ToArray();
        var usable = returns.Select(f => (margin:f, sale:ordinary.FlowPools[f.Basis],
            cashNotice:f.Refs.Last(), available:cash.N("commercial_proceeds/" + f.Refs.Last())))
            .Where(x => x.available > 0 && ordinary.SignalPools[x.cashNotice].Status == "received").ToArray();
        var groups = ordinary.FlowPools.Values.Where(flow => flow.Kind == "migration" &&
            flow.Status == "settled" && flow.Destination == Region).ToArray();
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory,"ordinary-M18.mms"),world.Save());
        File.WriteAllText(Path.Combine(directory,"ordinary.json"),JsonSerializer.Serialize(new {
            rules = SourceIdentity.Sha256, ordinary.Day, cash = cash.Silver, cash.WorkingCapital, returns, usable, groups,
            actualPayees = ordinary.Accounts.Keys.Where(id => id.StartsWith("arrival/",StringComparison.Ordinal)),
            actualWorkOffer = ordinary.SignalPools.Values.Where(row => row.Topic == AddressedWorkOffer.Topic),
            windows = OrdinaryWindows(ordinary,opening)
        },new JsonSerializerOptions { IncludeFields = true, WriteIndented = true }));

        Check(usable.Length > 0, "No still available received private net income in this fixed ordinary window.");
        var source = usable[0];
        var cutoff = ordinary.Batches[ordinary.Month];
        var arrival = groups.Select(flow => ResidentArrivalPresence.Read(ordinary,flow.Id,ordinary.Month))
            .FirstOrDefault(p => p != null && p.Lower > 0);
        string holder = arrival == null ? "wage:" + Region + ":textile_workers" :
            "arrival/" + Uri.EscapeDataString(arrival.Ticket);
        // The ordinary payroll model provides only the regional aggregate wage account.
        // Add nothing to World. The detached controlled projection has explicitly proven wages rights.
        var copied = world.State;
        if (!copied.Accounts.TryGetValue(holder, out var payee))
            copied.Accounts.Add(holder,payee = new Account { Id = holder, Location = Region });
        var terms = Terms(Region,holder,Employer,cutoff,arrival);
        var offer = arrival == null ? AddressedWorkOffer.Read(terms.delivered,terms.offer,terms.standing,cash,payee,19)
            : AddressedWorkOffer.ReadArrival(terms.delivered,terms.offer,terms.standing,cash,payee,copied,arrival.Ticket,19);
        Check(offer != null, "Controlled standing and known offer should be visible.");
        var chosen = Choose(offer,cutoff);
        Check(chosen != null, "The actual selection must precede any wages.");
        AddressedPayrollReservation Reserve(long net, long labour, bool consumed = false) =>
            AddressedPayroll.Prepare(opening,copied,19,offer,chosen,source.cashNotice,net,1,labour,1,1,consumed);
        var reserved = Reserve(source.available,1);
        Check(reserved?.ReservedSilver == 1 && reserved.Payment == source.sale.Id,
            "The original private settlement and its receipt must authorize the single reserved shift.");
        Check(Reserve(0,1) == null && Reserve(source.available,0) == null && Reserve(source.available,1,true) == null,
            "No work or repurchase without the same original cash, a free worker and unclaimed business.");
        var outcome = AddressedPayroll.Close(reserved,Work(reserved,1),source.available,1,false);
        var stopped = AddressedPayroll.Close(reserved,Work(reserved,0),source.available,1,false);
        Check(outcome?.N("paid_silver") == 1 && outcome.N("worked_hours") == 1 &&
            outcome.N("funding/" + source.cashNotice) == 1 && outcome.N("released_silver") == 0 &&
            stopped?.N("paid_silver") == 0 && stopped.N("released_silver") == 1,
            "Only actual measured work pays. A stopped shift releases the entire recognizable reservation.");
        Check(AddressedPayroll.Close(reserved,Work(reserved,1),source.available,1,true) == null &&
            AddressedPayroll.Close(reserved,Work(reserved,1),0,1,false) == null &&
            AddressedPayroll.Close(reserved,Work(reserved,1),source.available,0,false) == null,
            "A duplicate business or exhausted funding must reject the draft rather than mint a wage.");
        string before = ordinary.SignalPools[source.cashNotice].Status;
        copied.SignalPools[source.cashNotice].Status = "withheld";
        Check(Reserve(source.available,1) == null && cash.Silver == ordinary.Accounts[Employer].Silver &&
            before == ordinary.SignalPools[source.cashNotice].Status,
            "A missing original receipt cannot erase settled cash or release it for this work.");

        File.WriteAllText(Path.Combine(directory,"settlement-delta.json"),JsonSerializer.Serialize(
            new { controlled = true, actualCommercialFlow = source.sale, source.margin, source.cashNotice,
                source.available, arrival, holder, chosen, reserved, outcome, stopped,
                employerDebit = outcome.N("paid_silver"), payeeCredit = outcome.N("paid_silver"),
                nature = "actual economy input with controlled attendance; posting instruction, not a World commit" },
            new JsonSerializerOptions { IncludeFields = true, WriteIndented = true }));
        Console.WriteLine($"PASS P10 actual private commercial income {source.available}; controlled cash/labour/industry posting 1, stopped 0, repeat and withheld reject; no live payroll settlement.");
    }
}
