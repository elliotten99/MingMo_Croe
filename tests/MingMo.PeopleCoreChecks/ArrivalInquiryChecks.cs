using MingMo.Core;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.LocalContact;

internal static class ArrivalInquiryChecks
{
    private static void Require(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException(why);
    }

    private static void Archive(string directory, string name, string save)
    {
        if (directory == null) return;
        Directory.CreateDirectory(directory);
        using var file = new StreamWriter(new FileStream(Path.Combine(directory, name + ".mms"),
            FileMode.CreateNew, FileAccess.Write));
        file.Write(save);
    }

    internal static void Run(string output)
    {
        var options = new WorldOptions { StartYear = 1640, Seed = 0 };
        options.Parameters[World.DailyPhaseCheckpointOption] = new Record { Numbers = { ["enabled"] = 1 } };
        var normal = Game.OpenNew(options, Game.QualificationBaseline);
        normal.AdvanceTo(300);
        Archive(output,"D300-closed",normal.Save());
        var initial=normal.State;
        var earlier=initial.FlowPools.Values.Single(p=>p.Kind=="migration" && p.SettledMonth==7 &&
            p.Origin=="southeast" && p.Destination=="middle_yangtze");
        Require(earlier.People==8 && earlier.PeopleGroups.GetValueOrDefault("qualified")==1 &&
            !initial.SignalPools.Values.Any(o=>o.Topic==ArrivalVerification.InquiryTopic &&
                o.Values.S("ticket")==earlier.Id), "A historical skill label alone opened an inquiry.");
        var candidates=initial.FlowPools.Values.Where(p=>p.Kind=="migration" && p.Destination=="jianghuai" &&
            p.SettledMonth>=9).ToArray();
        var site=initial.Accounts["jianghuai"];
        Console.WriteLine($"D300 Jianghuai fiber={site.Fiber} silver={site.Silver} prior labor demand=" +
            initial.Domains["nonfarm"].Rows[site.Id].N("labor_requested"));
        foreach(var p in candidates)
            Console.WriteLine($"M{p.SettledMonth} {p.Origin}→{p.Destination} arrived {p.People}, " +
                $"general {p.PeopleGroups.GetValueOrDefault("qualified")}, eligible contact D301=" +
                ArrivalOfficeQualification.MayInquire(initial,p.Id,p.Destination,301));
        normal.AdvanceTo(301);
        var first=normal.State;
        var offers=first.SignalPools.Values.Where(o=>o.Topic==WageWorkDecision.OfferTopic &&
            o.SourceMonth==11).ToArray();
        foreach(var offer in offers) Console.WriteLine($"D301 funded call {offer.Source} hours={offer.Values.N("hours")}");
        Require(!first.SignalPools.Values.Any(o=>o.Topic==ArrivalVerification.InquiryTopic && o.SourceMonth==11),
            "The institution read its own uncommitted signal.");
        normal.AdvanceTo(302);
        var save=normal.Save();
        Archive(output,"D302-inquiries",save);
        var letters=normal.State.SignalPools.Values.Where(o=>o.Topic==ArrivalVerification.InquiryTopic &&
            o.SourceMonth==11).ToArray();
        foreach(var letter in letters)
            Console.WriteLine($"D302 invitation {letter.Values.S("region")} ticket={letter.Values.S("ticket")}");
        var ticket=candidates.Single(p=>p.SettledMonth==9 && p.Origin=="nanjing");
        string address="group:arrival/"+Uri.EscapeDataString(ticket.Id);
        bool Own(Observation o)=>o.Values.S("ticket")==ticket.Id;
        var invitation=letters.Single(Own);
        Require(invitation.Source=="region:jianghuai" && invitation.Recipient==address &&
            invitation.Status=="pending" && invitation.Values.N("due_day")==303 &&
            !invitation.Values.Text.ContainsKey("offer") && !invitation.Values.Numbers.ContainsKey("hours") &&
            !invitation.Values.Numbers.ContainsKey("unit_wage") && !invitation.Values.Numbers.ContainsKey("people") &&
            !invitation.Values.Refs.Any(id=>offers.Any(o=>o.Id==id)),
            "The inquiry disclosed another addressee's contract or allocated people.");
        var filed=normal.State.SignalPools.Values.Single(o=>Own(o) && o.Topic=="arrival_verification_request");
        Require(filed.Values.N("sent_day")==301 && filed.Values.N("received_day")==302 &&
            !normal.State.SignalPools.Values.Any(o=>Own(o) && o.Topic==ArrivalVerification.ResultTopic),
            "The original application failed to precede the invitation or was handled on receipt.");
        var held=Game.Restore(save);
        Require(held.Save()==save,"A pending inquiry changed on restore.");
        held.WithholdStatistic(invitation.Id,"only-the-local-inquiry");
        normal.AdvanceTo(303);
        held.AdvanceTo(303);
        const string request="arrival_qualification_request", disposition="arrival_qualification_disposition";
        Require(normal.View(address).Single(o=>o.Id==invitation.Id).Values.N("received_day")==303 &&
            !held.View(address).Any(o=>o.Id==invitation.Id) &&
            !normal.State.SignalPools.Values.Any(o=>Own(o) && o.Topic==request),"Premature or missing decision.");
        normal.AdvanceTo(305);
        held.AdvanceTo(305);
        var received=normal.View("region:jianghuai").Single(o=>Own(o) && o.Topic==request);
        Require(received.Source==address && received.Values.N("sent_day")==304 &&
            received.Values.N("received_day")==305 && received.Values.Refs.Contains(invitation.Id) &&
            received.Values.S("action")==ArrivalVerification.InquiryAction &&
            !held.View("region:jianghuai").Any(o=>Own(o) && o.Topic==request),
            "An intent was not based on the same delivered invitation.");
        normal.AdvanceTo(307);
        held.AdvanceTo(307);
        var ack=normal.View(address).Single(o=>Own(o) && o.Topic==disposition);
        Require(ack.Values.N("sent_day")==306 && ack.Values.N("received_day")==307 &&
            ack.Values.Refs.Contains(received.Id) && ack.Values.S("response")=="attach_to_original_request" &&
            !held.View(address).Any(o=>Own(o) && o.Topic==disposition),"The office did not handle the reply once.");
        Console.WriteLine("D303 invitation received, D304 requested, D305 office received, D306 linked, D307 reached. Held: no reply.");
        normal.AdvanceTo(330);
        held.AdvanceTo(330);
        var a=normal.State;
        var b=held.State;
        foreach(var branch in new[]{a,b})
        {
            var filing=branch.SignalPools.Values.Single(o=>Own(o) && o.Topic=="arrival_verification_request");
            var attachment=branch.SignalPools.Values.SingleOrDefault(o=>Own(o) &&
                o.Topic=="arrival_qualification_attachment");
            var result=branch.SignalPools.Values.SingleOrDefault(o=>Own(o) && o.Topic=="arrival_qualification_result");
            bool attached=branch==a;
            var review=branch.Batches[11].Facts["arrival_verification_performed"].Single(f=>f.S("ticket")==ticket.Id);
            Require(filing.SourceMonth==11 && filing.Id==filed.Id && filing.Status=="received" &&
                filing.Values.N("received_day")==302 && filing.Values.S("qualification_attachment")=="" &&
                !filing.Values.Refs.Contains(ack.Id) && review.N("day")==303 && review.Refs.Contains(filing.Id) &&
                (attachment!=null)==attached && (result!=null)==attached &&
                (!attached || attachment.Values.S("original_request")==filing.Id &&
                    attachment.Values.S("qualification_attachment")==ack.Id && attachment.Values.Refs.Contains(ack.Id) &&
                    attachment.Values.N("sent_day")==308 && attachment.Values.N("received_day")==309 &&
                    result.Values.N("sent_day")==310 && result.Values.N("received_day")==311 &&
                    result.Values.Refs.Contains(attachment.Id) && result.Values.S("verification")==review.Basis) &&
                !branch.Accounts.ContainsKey(address.Substring(6)) &&
                !branch.SignalPools.Values.Any(o=>o.Recipient==address && o.Topic==WageWorkDecision.OfferTopic),
                "A side request displaced the original filing or conferred wage rights.");
            Console.WriteLine($"D330 supplement={attached}, outcome={result?.Values.S("response")??"none"}, original={filing.Status}, unearned wage rights=0");
        }
        var pay=a.Batches[11].Facts.GetValueOrDefault("settlement")?.Where(f=>f.Topic=="private_wage_settled" &&
            f.Subject=="jianghuai").ToArray()??Array.Empty<Fact>();
        var alternate=b.Batches[11].Facts.GetValueOrDefault("settlement")?.Where(f=>f.Topic=="private_wage_settled" &&
            f.Subject=="jianghuai").ToArray()??Array.Empty<Fact>();
        Require(pay.Sum(p=>p.N("paid_silver"))==alternate.Sum(p=>p.N("paid_silver")) &&
            a.Accounts["jianghuai"].Silver==b.Accounts["jianghuai"].Silver &&
            a.Accounts["jianghuai"].People==b.Accounts["jianghuai"].People,
            "An evidence-only request changed payroll or people.");
        Console.WriteLine($"D330 original wage holder paid={pay.Sum(p=>p.N("paid_silver"))} in both branches.");
    }
}
