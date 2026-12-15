using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.LocalContact;

internal static class RegisterRoleChecks
{
    static void Check(bool ok,string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    // Published occupational and office profiles; the intervention touches one
    // pending local receipt. Both branches retain the physical treasury payment.
    internal static WorldOptions Options(bool enabled)
    {
        var o=new WorldOptions {StartYear=1627,Seed=29,HistoryEnabled=false};
        foreach(string key in new[]{"building_assets","outcome_feedback","cabinet_opportunity","repair_procurement"})
        {
            var flag=new Record();flag.Numbers["enabled"]=1;o.Parameters[key]=flag;
        }
        o.Parameters["repair_procurement"].Text["mode"]="purchase";
        var composition=new Record();composition.Numbers["enabled"]=1;composition.Numbers["opening_year"]=1627;
        foreach(var region in Geography.Create(o).Regions.Keys)
            composition.Numbers["initial_clerical/"+region]=region=="central_plains"?4:2;
        o.Parameters["population_composition"]=composition;
        if(enabled)
        {
            var flag=new Record();flag.Numbers["role_decisions"]=1;o.Parameters["regional_office"]=flag;
        }
        return o;
    }

    internal static void Run()
    {
        var normal=Game.Open(Options(true));
        Observation fee=null;
        for(int m=1;m<=13 && fee==null;m++)
        {
            normal.AdvanceTo(30*m);
            fee=normal.State.SignalPools.Values.FirstOrDefault(o=>o.Status=="pending" && o.Topic=="investment_settled" &&
                o.Recipient=="region:nanjing" && o.Values.S("purpose")=="register_review" && o.Values.N("amount")>0);
        }
        Check(fee!=null,"No ordinary register commission for this test");
        string common=normal.Save(),region="nanjing";
        var held=Game.Restore(common);
        Check(held.Save()==common,"Common office checkpoint changed on restore");
        held.WithholdStatistic(fee.Id,"loc-register-local-funding-receipt");
        normal.AdvanceTo(540);held.AdvanceTo(540);
        var s=normal.State;var h=held.State;
        var works=s.Batches.Values.SelectMany(b=>b.Facts["public"].Where(f=>f.Subject==region &&
            f.Topic=="regional_register_surveyed" && f.S("role_intent").Length>0 &&
            f.Refs.Contains(fee.Id)).Select(f=>(Month:b.Month,Fact:f))).ToList();
        Check(works.Count>0,"No role chose and actually charged the first real survey");
        var first=works[0];var batch=s.Batches[first.Month];
        var choice=batch.Facts["public"].Single(f=>f.Topic=="local_register_role_choice" && f.Subject==region);
        var done=LocalRegisterParticipation.ReadCompleted(s,batch.Month,region,choice.S("intent"));
        Check(done!=null && done.S("signer_role")=="commissioned_survey_clerks" && done.N("clerical_hours")==1 &&
            done.N("held_service_hours")==1 && done.Refs.Contains(fee.Id),"Chosen deputy survey must consume the original office and specialist session");
        Check(choice.S("read_commit")==s.Batches[batch.Month-1].Id && choice.N("read_month")==batch.Month-1 &&
            choice.S("appointment")=="" && choice.S("person_identity")=="unknown","Role or cutoff was assigned an unearned identity");
        Check(fee.Values.Refs.All(id=>s.FlowPools[id].Status=="settled" && h.FlowPools[id].Status=="settled" &&
            s.FlowPools[id].Silver==h.FlowPools[id].Silver),"Withheld notice altered actual treasury payment");
        Check(h.SignalPools[fee.Id].Status=="withheld" && !h.Batches[first.Month].Facts["public"]
            .Any(f=>f.Subject==region && f.Topic=="regional_register_surveyed"),"Withheld receipt still funded a local survey");
        var waits=s.Batches.Values.SelectMany(b=>b.Facts["public"].Where(f=>f.Subject==region && f.Topic=="local_register_role_choice" &&
            f.S("action")=="wait" && f.S("duty")=="certify_register" && f.S("prior_survey_intent")==choice.S("intent")).Select(f=>(b,f))).ToList();
        Check(waits.Count>0,"The funded deputy did not read the original surveyed case and hold it for the principal");
        foreach(var w in waits)
            Check(LocalRegisterParticipation.ReadCompleted(s,w.b.Month,region,w.f.S("intent"))==null &&
                !w.b.Facts["public"].Any(f=>f.Subject==region && f.Topic=="regional_register_certified"),"A waiting deputy issued a signed return");
        Check(LocalRegisterParticipation.ReadCompleted(s,batch.Month,"songjiang",choice.S("intent"))==null &&
            LocalRegisterParticipation.ReadCompleted(s,batch.Month,region,fee.Id)==null,"Another office or money receipt supplied an officeholder");
        Check(Game.Restore(held.Save()).StateHash()==held.StateHash(),"Withheld receipt failed replay");

        var old=Game.Open(Options(false));old.AdvanceTo(30*first.Month);
        var ob=old.State.Batches[first.Month];
        Check(ob.Facts["public"].Any(f=>f.Topic=="regional_register_surveyed" && f.Subject==region) &&
            !ob.Facts["public"].Any(f=>f.Topic=="local_register_role_choice"),"Legacy office path changed when the rule was off");
        Console.WriteLine("PASS local register role "+region+" M"+first.Month+" actual survey 1/0, sponsor amount="+fee.Values.N("amount")+
            " settled in both, original funding="+fee.Id+", prior intent read by waiting deputy M"+waits[0].b.Month+
            ", read commit="+choice.S("read_commit")+", personal identity unknown");
    }
}
