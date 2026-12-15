using System;
using System.Linq;
using System.Collections.Generic;
using MingMo.Core;
using MingMo.Core.People.LocalContact;
using MingMo.Core.People.Nature;
using MingMo.Core.People.Decisions;

internal static class ArrivalOfficeChecks
{
    static string Key(params string[] parts) => string.Join("/", parts.Select(Uri.EscapeDataString));

    internal static void Run()
    {
        int checks = 0;
        void Require(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
            checks++;
        }
        var s = ArrivalWorkChecks.ControlledArrival();
        var t = s.FlowPools["controlled/arrival"];
        t.PeopleGroups["qualified"] = 3;
        t.PeopleGroups["qualification_unknown"] = 7;
        const string group = "controlled/group", topic = "arrival_qualification_contact";
        string region = t.Destination, office = "region:" + region, actor = "group:arrival/" + Uri.EscapeDataString(t.Id);
        s.Month = 11; s.Day = 331;
        var cut = s.Batches[11] = new Batch { Month = 11, Id = "cut/11", CutoffExclusive = 330 };
        cut.OpeningBalances[region] = new Account { People = 9, Deaths = 1 };
        cut.Regions[region] = new RegionSettlement();
        cut.Facts["environment"] = new List<Fact> { new Fact { Topic = "region_environment_settled",
            Subject = region, Numbers = { ["month"] = 11, ["day"] = 330, ["births"] = 0, ["deaths"] = 0 } } };
        var account = s.Accounts[region];
        account.People = 9; account.Deaths = 1;
        account.Numbers["daily_household_day"] = 331;
        account.Numbers["daily_household_need"] = account.Numbers["daily_household_consumed"] = 1;
        var authority = s.Jurisdictions[region] = new Jurisdiction { Region = region, Controller = "local", ControllerSince = 5 };
        var desk = (s.Domains["public"] = new DomainState()).Row(region);
        desk.Text["controller"] = authority.Controller;
        desk.Numbers["backlog"] = 1;
        Observation Report(string sender, string to, string kind, int month, string subject)
        {
            string id = Key("stat",month.ToString(System.Globalization.CultureInfo.InvariantCulture),sender,to,kind,subject);
            var m = new Observation { Id = id, Status = "received", Source = sender, Recipient = to, Topic = kind,
                BatchId = s.Batches[month].Id, SourceMonth = month, DueMonth = month+1, ReceivedMonth = month+1 };
            m.Values.Refs.Add(t.Id);
            m.Values.Numbers["people"] = 10;
            if (subject != "")
            {
                m.Values.Text["ticket"] = m.Values.Text["business_key"] = m.Values.Text["observation_key"] = subject;
                m.Values.Text["region"] = region;
                m.Values.Text["group"] = group;
                m.Values.Numbers["through_month"] = 17;
            }
            s.Known[Key(to,kind,sender,subject)] = s.SignalPools[id] = m;
            s.Batches[month+1].ReachedStatistics.Add(id);
            return m;
        }
        var host = Report("region:"+t.Origin,office,"migration_arrived",8,"");
        host.Values.Text["origin"] = t.Origin;
        host.Values.Text["destination"] = region;
        host.Values.Numbers["as_of"] = 8;
        host.Values.Numbers["sent_day"] = 240;
        host.Values.Numbers["due_day"] = host.Values.Numbers["received_day"] = 241;
        host.Values.Text["received_commit"] = Key("correspondence-day",new string('a',64),"241");
        foreach (var part in t.PeopleGroups) host.Values.Numbers["people_group/"+part.Key] = part.Value;
        var processed = new Fact { Topic = topic, Subject = region, Basis = Key(topic,t.Id),
            Text = { ["ticket"] = t.Id, ["receipt"] = host.Id, ["recipient"] = office, ["region"] = region },
            Numbers = { ["reported_lower"] = 3, ["reported_upper"] = 10, ["read_day"] = 241, ["day"] = 242 },
            Refs = { t.Id,host.Id } };
        s.Batches[9].Facts[topic] = new List<Fact> { processed };
        var encounter = Report(office,actor,ArrivalVerification.OwnArrivalTopic,8,t.Id);
        encounter.Values.Refs.Add(group);
        var request = Report(actor,office,ResidentArrivalReview.RequestTopic,10,t.Id);
        request.Values.Text["intent"] = "check";
        request.Values.Text["encounter"] = encounter.Id;
        request.Values.Text["original_request"] = request.Id;
        request.Values.Refs.Add(encounter.Id);
        request.Values.Numbers["people"] = 9;
        bool Contact() => ArrivalOfficeQualification.MayInquire(s,t.Id,region,332);
        ArrivalOfficeQualification Check(long people = 9) =>
            ArrivalOfficeQualification.Read(s,t.Id,request.Id,host.Id,people);
        Require(Contact() && Check().CanReconcile && Check().ReportedLower == 2, "same case after anonymous loss");
        Require(!ArrivalOfficeQualification.MayInquire(s,t.Id,region,331), "not prior close");
        Require(!Check(10).CanReconcile && Check(7).Reason == "no_proven_overlap", "attendance bounds");
        authority.ControllerSince = 9;
        Require(!Contact() && !Check().CanReconcile, "old authority");
        authority.ControllerSince = 5;
        request.Status = "pending";
        Require(Contact() && !Check().CanReconcile, "contact is not request");
        request.Status = "received";
        encounter.Status = "pending";
        Require(!Contact() && !Check().CanReconcile, "group not reached");
        encounter.Status = "received";
        desk.Numbers["registrar_backlog"] = 1;
        Require(Contact() && !Check().CanReconcile, "registrar not ordinary vacancy");
        desk.Numbers["registrar_backlog"] = 0;
        desk.Numbers["slots"] = 4;
        Require(!Check().CanReconcile, "no slot");
        desk.Numbers["slots"] = 2;
        processed.Text["ticket"] = "other";
        Require(!Contact() && !Check().CanReconcile, "no other file");
        processed.Text["ticket"] = t.Id;
        encounter.Values.Numbers["through_month"] = 11;
        Require(!Contact() && !Check().CanReconcile, "expired");
        encounter.Values.Numbers["through_month"] = 17;
        var newer = Report(host.Source,office,host.Topic,10,"");
        newer.Values.Refs.Clear(); newer.Values.Refs.Add("other");
        newer.Values.Numbers["received_day"] = 301;
        Require(ArrivalQualificationContact.Read(s,t.Id,office,"qualified").Receipt == "" &&
            Contact() && Check().ReportedLower == 2, "later report cannot overwrite case file");
        host.Status = "pending";
        Require(!Contact() && !Check().CanReconcile, "withheld original not repaired by later receipt");
        host.Status = "received";
        processed.Numbers["reported_lower"] = 8;
        Require(!Contact() && !Check().CanReconcile, "forged read");
        processed.Numbers["reported_lower"] = 3;
        t.PeopleGroups.Remove("qualified");
        host.Values.Numbers.Remove("people_group/qualified");
        t.PeopleGroups["qualification_unknown"] = host.Values.Numbers["people_group/qualification_unknown"] = 10;
        Require(!Contact() && Check().Reason == "unknown_arrival_qualification",
            "unknown credentials do not become affirmative");
        Require(ResidentArrivalReview.Verify(s,ResidentArrivalPresence.Read(s,t.Id,s.Month),request,host.Id) != null,
            "unchanged underlying arrival review");
        Console.WriteLine($"PASS controlled office checks={checks} historical=3 verified=9/10 intersection=2 no grants");
    }
}
