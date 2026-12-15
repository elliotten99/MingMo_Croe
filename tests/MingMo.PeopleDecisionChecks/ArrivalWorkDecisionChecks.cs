using System;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Nature;
using MingMo.Core.People.Livelihood;
using MingMo.Core.People.Decisions;

// Hold the same controlled arrival and employment evidence used in LOC.
// The day projection changes independently of the original pay and roster.
internal static class ArrivalWorkDecisionChecks
{
    const string Region="middle_yangtze", Business="controlled/work", Skill="controlled/spinning";
    private static WorldState ControlledArrival()
    {
        var state=new WorldState{Month=10,Day=300};
        var ticket=new FlowPool{Id="controlled/arrival",Kind="migration",Origin="central_plains",
            Destination=Region,Status="settled",People=10,StartMonth=7,DueMonth=8,SettledMonth=8,
            BatchId="cut/7",Route={"route"}};
        state.FlowPools.Add(ticket.Id,ticket);
        foreach(var id in new[]{Region,ticket.Origin})state.Accounts.Add(id,new Account{Id=id,Location=id});
        for(int m=7;m<=10;m++)state.Batches.Add(m,new Batch{Id="cut/"+m,Month=m,CutoffExclusive=m*30});
        state.Batches[7].PostedFlows.Add(ticket.Id);
        state.Batches[8].SettledFlows.Add(ticket.Id);
        var group=new Fact{Topic=ResidentArrivalPresence.ArrivalGroupTopic,Subject=Region,Basis="controlled/group",
            Text={["ticket"]=ticket.Id,["origin"]=ticket.Origin},
            Numbers={["day"]=240,["arrival_month"]=8,["people"]=10},Refs={ticket.Id}};
        state.Batches[8].Facts.Add(group.Topic,new System.Collections.Generic.List<Fact>{group});
        for(int m=9;m<=10;m++)
        {
            var b=state.Batches[m];
            int deaths=m==9?1:0;
            b.OpeningBalances[Region]=new Account{People=9+deaths};
            b.Regions[Region]=new RegionSettlement{Deaths=deaths};
            b.Facts["environment"]=new System.Collections.Generic.List<Fact>{
                new Fact{Subject=Region,Topic="region_environment_settled",Numbers={
                    ["month"]=m,["day"]=m*30,["births"]=0,["deaths"]=deaths}}};
        }
        return state;
    }


    internal static void Run(Action<bool,string> check)
    {
        var fixture=ControlledArrival();
        var ticket=fixture.FlowPools.Values.Single();
        string holder="arrival/"+Uri.EscapeDataString(ticket.Id), address="group:"+holder;
        var current=ResidentArrivalPresence.Read(fixture,ticket.Id,10);
        const string payer="private:middle_yangtze:controlled";
        fixture.Accounts.Add(holder,new Account{Id=holder,Location=Region});
        fixture.Accounts.Add(payer,new Account{Id=payer,Location=Region,Silver=2});
        var terms=new Fact{Topic=AddressedWorkOffer.Topic,Subject=Region,Basis="controlled/terms",
            Text={["business_key"]=Business,["recipient"]=holder,["task"]="spinning",["payer"]=payer,
                ["authority"]="controlled/employer",["required_qualification"]=Skill},
            Numbers={["as_of"]=9,["valid_until"]=11,["hours"]=4,["unit_wage"]=1,["spendable"]=2},
            Refs={"controlled/employer"}};
        var right=new Fact{Topic=AddressedWorkOffer.StandingTopic,Subject=Region,Basis="controlled/right",
            Text={["business_key"]=Business,["ticket"]=ticket.Id,["recipient"]=holder,["address"]=address,
                ["task"]="spinning",["authority"]="controlled/worker",["arrival_group"]=current.Group,
                ["read_cutoff"]=current.Cutoff,["current_qualification"]=Skill,["qualification_basis"]="controlled/recognition"},
            Numbers={["as_of"]=10,["valid_until"]=11,["available_hours"]=3},
            Refs={"controlled/worker",ticket.Id,current.Group,current.Cutoff,"controlled/recognition"}};
        var sent=fixture.Batches[9];
        sent.Facts.Add("controlled",new System.Collections.Generic.List<Fact>{terms});
        var standing=new System.Collections.Generic.List<Fact>{right};
        fixture.Batches[10].Facts.Add("controlled",standing);
        var notice=new Observation{Id="controlled/notice",Source=payer,Recipient=address,Topic=terms.Topic,
            SourceMonth=9,DueMonth=10,ReceivedMonth=10,Status="received",BatchId=sent.Id};
        foreach(var k in new[]{"business_key","recipient","task","payer","required_qualification"})notice.Values.Text[k]=terms.S(k);
        foreach(var k in new[]{"as_of","valid_until","hours","unit_wage"})notice.Values.Numbers[k]=terms.N(k);
        notice.Values.Text["offer"]=terms.Basis; notice.Values.Text["region"]=Region;
        notice.Values.Refs.Add(terms.Basis);
        fixture.SignalPools.Add(notice.Id,notice);
        var arrivals=fixture.Batches[10].ReachedStatistics;
        arrivals.Add(notice.Id);
        fixture.Day=315;
        var local=fixture.Accounts[Region];
        local.People=9;
        local.Deaths=fixture.Batches[10].OpeningBalances[Region].Deaths=1;
        local.Numbers["daily_household_day"]=315;
        local.Numbers["daily_household_need"]=1;
        local.Numbers["daily_household_consumed"]=1;
        fixture.Known.Add("controlled",notice);
        const string window="shift/316";
        foreach(var row in new Record[]{terms,notice.Values})
        {
            row.Numbers["work_day"]=316;
            row.Numbers["hours_per_applicant"]=2;
            row.Numbers["terms_version"]=1;
        }
        right.Numbers["shift_day"]=316;
        right.Text["shift_basis"]=window;
        right.Refs.Add(window);
        right.Text["offer"]=terms.Basis;
        right.Refs.Add(terms.Basis);
        var cut=new DecisionReadPoint("world","committed",315,315,DecisionReadPhase.DayClosed);
        var shift=ResidentArrivalIntake.OnSettlement(fixture.Batches[8],ticket);
        ResidentProjection Tag(ResidentProjection view,string name,string value,long? count=null)
        {
            var row=view.Slices.Single(s=>view.Slices.Count==1 || s.Labels.ContainsKey("current_group"));
            return PeopleNatureGroups.Refine(view,view.Revision,row.Key,"change/"+name,name,value,count??row.People).Projection;
        }
        shift=Tag(shift,"current_group",current.Group,2);
        foreach(var pair in new[]{("current_cutoff",current.Cutoff),("current_qualification",Skill),
            ("qualification_basis",right.S("qualification_basis")),("shift_day","316"),("shift_business",Business),
            ("shift_basis",window),("standing_basis",right.Basis),("shift_seen",Business),
            ("shift_notice",notice.Id),("shift_hours","2"),("shift_use","Free"),
            ("shift_world",cut.WorldKey),("shift_commit",cut.CommitId)})
            shift=Tag(shift,pair.Item1,pair.Item2);
        (PersonActionIntent Intent,string Reason,long ApplicationLimit) Read(ResidentProjection view) =>
            ArrivalWorkDecision.Read(fixture,ticket.Id,Business,Skill,view,cut);
        check(Read(shift).Reason=="no_confirmed_uncommitted_choice","arrival free capacity alone is not consent");
        shift=Tag(shift,"choice","trial");
        check(Read(shift).Intent==null,"missing outstanding time cannot be treated as zero");
        shift=Tag(shift,"shift_held_hours","0");
        var selected=Read(shift);
        check(selected.ApplicationLimit==1 && selected.Intent?.ActorId==holder && selected.Intent.WorkHours==2 &&
            selected.Intent.ReadAt.Day==315 && selected.Intent.ThroughDay==316 &&
            selected.Intent.BasisIds.SequenceEqual(new[]{notice.Id,right.Basis,window}.OrderBy(x=>x,StringComparer.Ordinal)),
            "D315 closed, two eligible less one anonymous exit, one D316 application on two funded hours");
        foreach(var (key,value) in new[]{("shift_use","CareDuty"),("shift_use","PublicDuty"),
            ("shift_held_hours","1"),("shift_commit","other"),("shift_world","other"),("shift_notice","other"),
            ("task","other"),("shift_day","315"),("choice","refused"),("pay_basis","paid")})
            check(Read(Tag(shift,key,value)).ApplicationLimit==0,"no claim on "+key+"="+value);
        check(Read(Tag(shift,"shift_held_hours","1",1)).Intent==null,
            "one held plus one possible exit can leave no free worker");
        check(Read(shift).Intent?.Id==selected.Intent.Id && fixture.Accounts[payer].Silver==2,
            "retry changes neither payment nor proposal identity");
        notice.Values.Numbers["terms_version"]=2;
        check(Read(shift).Intent==null,"a replacement cannot masquerade as first terms");
        notice.Values.Numbers["terms_version"]=1;
        terms.Numbers["terms_version"]=2;
        check(Read(shift).Intent==null,"a dated copy cannot supersede different original terms");
        terms.Numbers["terms_version"]=1;
        check(ArrivalWorkDecision.Read(fixture,ticket.Id,Business,Skill,shift).Intent==null,
            "current knowledge cannot invent an authoritative day stamp");
        arrivals.Clear();
        check(Read(shift).Reason=="unconfirmed_delivery","copy without committed delivery cannot create knowledge");
        fixture.Accounts.Remove(holder);
        check(Read(null).Reason=="no_bound_payee","missing holder remains the first real blocker");
    }
}
