using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.LocalContact;

internal static class ArrivalQualificationChecks
{
    static string Key(params string[] parts) => string.Join("/", parts.Select(Uri.EscapeDataString));

    internal static void Run()
    {
        var s = ArrivalWorkChecks.ControlledArrival();
        var first = s.FlowPools["controlled/arrival"];
        const string topic = "migration_arrived";
        string host = "region:" + first.Destination;
        int checks = 0;
        void Require(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
            checks++;
        }
        FlowPool Add(string id, string origin)
        {
            var p = new FlowPool { Id = id, Origin = origin, Destination = first.Destination,
                People = 3, Kind = "migration", Status = "settled", BatchId = "cut/7",
                StartMonth = 7, DueMonth = 8, SettledMonth = 8, Route = {"route"} };
            s.Accounts[origin] = new Account { Id = origin, Location = origin };
            s.Batches[7].PostedFlows.Add(id);
            s.Batches[8].SettledFlows.Add(id);
            s.FlowPools.Add(id, p);
            return p;
        }
        Observation Deliver(FlowPool p)
        {
            string from = "region:" + p.Origin;
            string id = Key("stat","8",from,host,topic,"");
            var n = new Observation { Id = id, Source = from, Recipient = host, Topic = topic,
                BatchId = "cut/8", SourceMonth = 8, DueMonth = 9, ReceivedMonth = 9, Status = "received" };
            n.Values.Numbers["as_of"] = 8;
            n.Values.Numbers["people"] = p.People;
            n.Values.Text["origin"] = p.Origin;
            n.Values.Text["destination"] = p.Destination;
            n.Values.Refs.Add(p.Id);
            foreach (var pair in p.PeopleGroups) n.Values.Numbers["people_group/" + pair.Key] = pair.Value;
            s.SignalPools[id] = n;
            s.Batches[9].ReachedStatistics.Add(id);
            s.Known[Key(host,topic,from,"")] = n;
            return n;
        }
        ArrivalQualificationContact Read(FlowPool p, string requirement = "qualified") =>
            ArrivalQualificationContact.Read(s,p.Id,host,requirement);
        first.PeopleGroups["qualification_unknown"] = 10;
        var other = Add("other","second_origin");
        other.PeopleGroups["qualified"] = 2;
        other.PeopleGroups["qualification_unknown"] = 1;
        var b = Deliver(other);
        Require(Read(first).Receipt == "", "no borrowed receipt");
        var identity = new Observation { Id = "identity-only", Topic = MingMo.Core.People.Decisions.ArrivalVerification.ResultTopic,
            Source = host, Recipient = "group:arrival/"+Uri.EscapeDataString(first.Id), Status = "received",
            BatchId = "cut/8", SourceMonth = 8, DueMonth = 9, ReceivedMonth = 9 };
        identity.Values.Text["response"] = "verified";
        identity.Values.Refs.Add(first.Id);
        s.SignalPools.Add(identity.Id, identity);
        s.Batches[9].ReachedStatistics.Add(identity.Id);
        s.Known[Key(identity.Recipient,identity.Topic,host,first.Id)] = identity;
        Require(Read(first).ReportedLower == null && Read(first).Receipt == "", "identity alone grants no skills");
        var a = Deliver(first);
        Require(Read(first).Reason == "unknown_arrival_qualification" && Read(first).ReportedUpper == null,
            "unknown is not ineligible");
        Require(Read(other).Receipt == b.Id && Read(other).ReportedLower == 2 &&
            Read(other).ReportedUpper == 3 && Read(other).Reason == "", "two independent arrivals");
        Require(Read(other,"clerical").ReportedLower == null, "no inferred occupation");
        Require(ArrivalQualificationContact.Read(s,other.Id,"group:arrival/"+Uri.EscapeDataString(other.Id),
            "qualified").Receipt == "", "no delegation");
        b.Status = "pending";
        Require(Read(other).Receipt == "" && Read(first).Receipt == a.Id, "not received");
        b.Status = "received";
        s.Batches[9].ReachedStatistics.Remove(b.Id);
        Require(Read(other).Receipt == "", "missing receipt commit");
        s.Batches[9].ReachedStatistics.Add(b.Id);
        string key = Key(host,topic,b.Source,"");
        s.Known.Remove(key);
        Require(Read(other).Receipt == "", "archive alone");
        s.Known[key] = b;
        b.Values.Numbers["people_group/qualified"] = 3;
        Require(Read(other).Reason == "composition_not_reconciled", "source conflict");
        b.Values.Numbers["people_group/qualified"] = 2;
        var third = Add("third",other.Origin);
        third.PeopleGroups["qualified"] = 3;
        b.Values.Refs.Add(third.Id);
        b.Values.Numbers["people"] += 3;
        b.Values.Numbers["people_group/qualified"] += 3;
        Require(Read(third).Reason == "pooled_arrivals" && Read(other).ReportedLower == null,
            "same-source total not attributable");
        b.Values.Refs.Reverse();
        Require(Read(other).Reason == "pooled_arrivals" && Read(third).ReportedUpper == null,
            "order independent");
        // Separate census mode, not a second classification of the coarse population.
        s = ArrivalWorkChecks.ControlledArrival();
        var detail = s.FlowPools[first.Id];
        detail.PeopleGroups["other_qualified"] = 3;
        detail.PeopleGroups["other_residents"] = 7;
        Deliver(detail);
        Require(Read(detail,"clerical").Reason == "no_reported_match" &&
            Read(detail,"clerical").ReportedUpper == 0 && Read(detail).ReportedLower == 3,
            "documented absence in the detailed partition only");
        Require(Read(detail,"spinning").ReportedUpper == null, "unsupported");
        // Daily handover variant only. Same ID, no second publication.
        s = new WorldState { Month = 7, Day = 210 };
        for (int m = 6; m <= 7; m++)
            s.Batches[m] = new Batch { Month = m, Id = "cut/" + m, CutoffExclusive = 30 * m };
        var flow = new FlowPool { Id = "daily", Origin = "from", Destination = first.Destination,
            Kind = "migration", Status = "settled", BatchId = "cut/6", StartMonth = 6, DueMonth = 7,
            SettledMonth = 7, People = 3, PeopleGroups = { ["qualified"] = 3 }, Route = {"route"} };
        s.FlowPools.Add(flow.Id, flow);
        s.Batches[6].PostedFlows.Add(flow.Id);
        s.Batches[7].SettledFlows.Add(flow.Id);
        foreach (string place in new[] { flow.Origin, flow.Destination })
            s.Accounts[place] = new Account { Id = place, Location = place };
        string source = "region:" + flow.Origin;
        string dailyId = Key("stat","7",source,host,topic,"");
        string dailyKey = Key(host,topic,source,"");
        string stamp = Key("correspondence-day",new string('a',64),"211");
        var n = new Observation { Id = dailyId, Source = source, Recipient = host, Topic = topic,
            BatchId = "cut/7", SourceMonth = 7, DueMonth = 8, ReceivedMonth = 8, Status = "received" };
        n.Values.Refs.Add(flow.Id);
        n.Values.Text["origin"] = flow.Origin;
        n.Values.Text["destination"] = flow.Destination;
        n.Values.Text["received_commit"] = stamp;
        n.Values.Numbers["as_of"] = 7;
        n.Values.Numbers["people"] = n.Values.Numbers["people_group/qualified"] = 3;
        n.Values.Numbers["sent_day"] = 210;
        n.Values.Numbers["due_day"] = n.Values.Numbers["received_day"] = 211;
        s.SignalPools[dailyId] = s.Known[dailyKey] = n;
        Require(Read(flow).Receipt == "", "early visibility");
        s.Day = 211;
        Require(Read(flow).ReportedLower == 3 && Read(flow).Receipt == dailyId, "D211 close for D212");
        n.Values.Text["received_commit"] = stamp + "0";
        Require(Read(flow).Receipt == "", "stamp on a different day");
        n.Values.Text["received_commit"] = stamp;
        n.Values.Numbers["due_day"] = 210;
        Require(Read(flow).Receipt == "", "no same day handover");
        n.Values.Numbers["due_day"] = 211;
        n.BatchId = "another";
        Require(Read(flow).Receipt == "", "wrong original commit");
        n.BatchId = "cut/7";
        n.Values.Refs[0] = "different";
        Require(Read(flow).Receipt == "", "other ticket");
        n.Values.Refs[0] = flow.Id;
        s.Known[dailyKey] = new Observation { Id = dailyId };
        Require(Read(flow).Receipt == "", "inbox body mismatch");
        s.Known[dailyKey] = n;
        s.Day = 240; s.Month = 8;
        var summary = s.Batches[8] = new Batch { Month = 8, Id = "cut/8", CutoffExclusive = 240 };
        Require(Read(flow).Receipt == "", "missing summary");
        summary.ReachedStatistics.Add(dailyId);
        Require(Read(flow).Receipt == dailyId && Read(flow).ReportedLower == 3 &&
            summary.ReachedStatistics.Count == 1, "same committed receipt summarized once");
        summary.ReachedStatistics.Add(dailyId);
        Require(Read(flow).Receipt == "", "duplicate summary");
        summary.ReachedStatistics.Remove(dailyId);
        n.Values.Text.Remove("received_commit");
        Require(Read(flow).Receipt == "", "partial envelope cannot revert to monthly");
        Console.WriteLine($"PASS controlled arrival qualification checks={checks} pooled=blocked unknown=unknown");
    }
}
