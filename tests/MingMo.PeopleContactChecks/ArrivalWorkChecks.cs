using System;
using System.Linq;
using System.IO;
using MingMo.Core;
using MingMo.Core.People.LocalContact;
using MingMo.Core.People.Livelihood;
using MingMo.Core.People.Nature;

internal static class ArrivalWorkChecks
{
    const string Region="middle_yangtze", Business="controlled/work", Skill="controlled/spinning";
    static void Require(bool test,string reason)
    {
        if(!test)throw new InvalidOperationException(reason);
    }

    internal static void Run(string path)
    {
        if(path=="--current")
        {
            var controlled=ControlledArrival();
            CheckTerms(controlled,controlled.FlowPools["controlled/arrival"]);
            var mid=ControlledArrival();
            mid.Day=315;
            var account=mid.Accounts[Region];
            account.People=9;
            account.Deaths=mid.Batches[10].OpeningBalances[Region].Deaths=1;
            account.Numbers["daily_household_day"]=315;
            account.Numbers["daily_household_need"]=1;
            account.Numbers["daily_household_consumed"]=1;
            CheckTerms(mid,mid.FlowPools["controlled/arrival"]);
            return;
        }
        var world=Game.Restore(File.ReadAllText(path));
        var state=world.State;
        Require(state.Day==240,"Expected frozen D240.");
        var ticket=state.FlowPools.Values.Single(f=>f.Kind=="migration" && f.SettledMonth==8 &&
            f.Origin=="central_plains" && f.Destination==Region);
        var presence=ResidentArrivalPresence.Read(state,ticket.Id,state.Month);
        string holder="arrival/"+Uri.EscapeDataString(ticket.Id), address="group:"+holder;
        var facts=state.Batches[8].Facts.Values.SelectMany(r=>r).Where(r=>r.Subject==Region).ToArray();
        var industrial=facts.Single(f=>f.Topic=="industrial_labor");
        var labor=facts.Single(f=>f.Topic=="private_wage_labor_available");
        int notices=state.SignalPools.Values.Count(n=>n.Recipient==address && n.Topic==AddressedWorkOffer.Topic);
        int rights=facts.Count(f=>f.Topic==AddressedWorkOffer.StandingTopic && f.S("ticket")==ticket.Id);
        Require(ticket.People==10 && presence.Lower==10 && presence.HistoricalQualification["qualification_unknown"]==10 &&
            notices==0 && rights==0 && !state.Accounts.ContainsKey(holder) &&
            ArrivalWorkContact.Read(state,ticket.Id,"","").Reason=="no_bound_payee","ordinary evidence changed");
        Console.WriteLine($"D240 {ticket.Origin}->{Region} present={presence.Lower} unknown=10 industrial requested={industrial.N("requested")} assigned={industrial.N("workers")} trial={labor.N("trial_workers")} addressed={notices} standing={rights} no_bound_payee");

        // Controlled candidate only, after two actual closes. Mutate only the
        // exported snapshot, never World or the frozen D240 archive.
        world.AdvanceTo(300);
        string before=world.StateHash();
        CheckTerms(world.State,ticket);
        Require(world.StateHash()==before,"fixture leaked into World");
        world.AdvanceTo(315);
        before=world.StateHash();
        CheckTerms(world.State,ticket);
        Require(world.StateHash()==before,"mid-period fixture leaked into World");
    }

    // No archived build or synthetic entry in the live World. One anonymous
    // loss after admission leaves a conservative lower bound of nine.
    internal static WorldState ControlledArrival()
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

    private static void CheckTerms(WorldState fixture,FlowPool ticket)
    {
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
        void Expect(string reason)
        {
            var result=ArrivalWorkContact.Read(fixture,ticket.Id,Business,Skill);
            Require(result.Reason==reason && (reason==""?result.Offer?.AvailableHours==2:result.Offer==null),
                $"Expected {reason}, got {result.Reason}");
        }
        Expect("no_unique_addressed_terms");
        fixture.Known.Add("controlled",notice);
        Expect("");
        notice.Recipient="group:wage:"+Region+":textile_workers";
        Expect("no_unique_addressed_terms");
        notice.Recipient=address;
        arrivals.Remove(notice.Id); Expect("unconfirmed_delivery"); arrivals.Add(notice.Id);
        standing.Clear(); Expect("no_unique_standing"); standing.Add(right);
        right.Text["current_qualification"]="qualification_unknown"; Expect("no_current_recognition");
        right.Text["current_qualification"]=Skill;
        right.Text["read_cutoff"]=sent.Id; Expect("terms_or_capacity_unproven");
        right.Text["read_cutoff"]=current.Cutoff;
        fixture.Accounts[payer].WorkingCapital=2; Expect("terms_or_capacity_unproven");
        fixture.Accounts[payer].WorkingCapital=0; Expect("");
        DailyLimits(fixture,ticket,current,terms,right,notice);
        Console.WriteLine("PASS controlled: attributed offer upper bound 2, absent knowledge, other recipient, missing delivery, missing standing, unknown skill, stale cut and protected funds blocked. No hire/payment.");
    }

    private static void DailyLimits(WorldState state,FlowPool ticket,ResidentArrivalPresence present,
        Fact offer,Fact standing,Observation notice)
    {
        long lost=ticket.People-present.Lower;
        var arrived=ResidentArrivalIntake.OnSettlement(state.Batches[8],ticket);
        ResidentProjection Mark(ResidentProjection view,string key,string value,long? people=null)
        {
            var slice=view.Slices.Single(row=>row.Labels.ContainsKey("current_group") || view==arrived);
            return PeopleNatureGroups.Refine(view,view.Revision,slice.Key,"fixture/"+key,key,value,people??slice.People).Projection;
        }
        var shift=Mark(arrived,"current_group",present.Group,lost+1);
        foreach(var pair in new[]{("current_cutoff",present.Cutoff),("current_qualification",Skill),
            ("qualification_basis",standing.S("qualification_basis")),("shift_day","301"),("shift_business",Business),
            ("shift_basis","day/301/free"),("standing_basis",standing.Basis),("shift_seen",Business),
            ("shift_notice",notice.Id),("shift_hours","2"),("shift_use","Free")})
            shift=Mark(shift,pair.Item1,pair.Item2);

        void Limit(ResidentProjection view,long expected,string reason)
        {
            var result=ArrivalWorkContact.Read(state,ticket.Id,Business,Skill,view);
            Require(result.Offer?.AvailableHours==2 && result.ApplicationLimit==expected && result.Reason==reason,
                $"expected {expected}/{reason} got {result.ApplicationLimit}/{result.Reason}");
        }
        if(state.Day==315)
        {
            var account=state.Accounts[Region];
            var verified=ResidentArrivalPresence.ReadClosedDay(state,ticket.Id,315,present.Cutoff);
            Require(verified!=null && verified.CutoffDay==300 && verified.VerifiedDay==315 &&
                verified.Lower==present.Lower,"unverified mid-period attendance");
            foreach(var record in new Record[]{offer,notice.Values})
            {
                record.Numbers["work_day"]=316;
                record.Numbers["hours_per_applicant"]=1;
            }
            standing.Numbers["shift_day"]=316;
            standing.Text["shift_basis"]="day/316/free"; standing.Refs.Add("day/316/free");
            standing.Text["offer"]=offer.Basis; standing.Refs.Add(offer.Basis);
            Limit(shift,0,"no_proven_free_subset");
            var mid=Mark(Mark(shift,"shift_day","316"),"shift_basis","day/316/free");
            Limit(mid,1,"");
            account.Numbers["daily_household_day"]=314;
            Limit(mid,0,"no_closed_day_presence");
            account.Numbers["daily_household_day"]=315;
            account.People--; account.MigrationOut++;
            Limit(mid,0,"no_proven_free_subset");
            account.People++; account.MigrationOut--;
            Limit(Mark(mid,"shift_notice","other/notice"),0,"no_proven_free_subset");
            Limit(Mark(mid,"qualification_basis","other/recognition"),0,"no_proven_free_subset");
            Limit(Mark(mid,"shift_use","CareDuty"),0,"no_proven_free_subset");
            standing.Numbers["shift_day"]=315;
            Limit(mid,0,"no_daily_standing");
            standing.Numbers["shift_day"]=316;
            offer.Numbers["valid_until"]=notice.Values.Numbers["valid_until"]=10;
            Require(ArrivalWorkContact.Read(state,ticket.Id,Business,Skill,mid).Offer==null,"expired offer revived");
            offer.Numbers["valid_until"]=notice.Values.Numbers["valid_until"]=11;
            Limit(mid,1,"");
            Console.WriteLine($"Controlled D315->D316: monthly anchor D300, verified D315, applications 1. Stale daily account, notice, recognition, occupied shift or expired terms blocked.");
            return;
        }
        Limit(shift,0,"no_daily_terms");
        foreach(var record in new Record[]{offer,notice.Values})
        {
            record.Numbers["work_day"]=301;
            record.Numbers["hours_per_applicant"]=1;
        }
        Limit(shift,0,"no_daily_standing");
        standing.Numbers["shift_day"]=301;
        standing.Text["shift_basis"]="day/301/free"; standing.Refs.Add("day/301/free");
        standing.Text["offer"]=offer.Basis; standing.Refs.Add(offer.Basis);
        Limit(null,0,"no_daily_standing");
        Limit(shift,1,"");
        Limit(arrived,0,"no_proven_free_subset");
        foreach(var pair in new[]{("shift_use","CareDuty"),("shift_use","PublicDuty"),("shift_day","302"),
            ("qualification_basis","other/qualification"),("standing_basis","other/standing"),
            ("shift_basis","other/shift"),("current_group","other/group"),("current_cutoff","other/cut"),
            ("shift_business","other/business"),("shift_seen","other/business"),("shift_notice","other/notice"),
            ("shift_hours","0")})
            Limit(Mark(shift,pair.Item1,pair.Item2),0,"no_proven_free_subset");
        if(lost>0)
        {
            var divided=Mark(shift,"separate_label","one",1);
            Limit(divided,1,"");
            Limit(Mark(shift,"shift_use","CareDuty",1),0,"no_proven_free_subset");
        }
        notice.Values.Numbers["hours_per_applicant"]=2;
        Limit(shift,0,"no_daily_terms");
        offer.Numbers["hours_per_applicant"]=2;
        Limit(shift,1,"");
        Limit(Mark(shift,"shift_hours","1"),0,"no_proven_free_subset");
        notice.Values.Numbers["hours_per_applicant"]=offer.Numbers["hours_per_applicant"]=3;
        Limit(Mark(shift,"shift_hours","3"),0,"incomplete_shift_funding");
        state.Day=301;
        standing.Numbers["shift_day"]=notice.Values.Numbers["work_day"]=offer.Numbers["work_day"]=302;
        Limit(Mark(Mark(shift,"shift_day","302"),"shift_hours","3"),0,"no_closed_day_presence");
        Console.WriteLine($"Controlled D300->D301: {lost+1} free, possible exits {lost}, offer ceiling 2h, applications 1. No payroll.");
    }
}
