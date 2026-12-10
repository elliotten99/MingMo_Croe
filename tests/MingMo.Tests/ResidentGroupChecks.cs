using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

namespace MingMo.Tests
{
    public static class ResidentGroupChecks
    {
        private static DomainState Initial(Opening o) => new DomainState();
        private static DomainPlan Idle(MonthInput i) => new DomainPlan();
        private static DomainPlan Civil(MonthInput i)
        {
            var p=new DomainPlan();
            foreach(string r in i.Opening.Regions.Keys)
                p.Jurisdictions[r]=new Jurisdiction{Region=r,Controller="p",Collector="p",LegalPolity="p"};
            return p;
        }
        private static DomainPlan Census(MonthInput i)
        {
            var p=new DomainPlan();
            foreach(string rid in i.Opening.Regions.Keys)
            {
                var a=i.Accounts[rid];long initial=rid=="origin"?4L:0;
                long clerks=initial+a.N("skill_in/clerical")-a.N("skill_out/clerical");
                long general=initial+a.N("skill_in/other_qualified")-a.N("skill_out/other_qualified");
                var r=new RegionSettlement{QualifiedWorkers=clerks+general,QualifiedServiceWorkers=clerks,ClericalServiceWorkers=clerks};
                r.ResidentGroups["clerical"]=clerks;
                r.ResidentGroups["other_qualified"]=general;
                r.ResidentGroups["other_residents"]=a.People-clerks-general;
                if(i.Options.Parameters["test"].S("fault")=="census" && i.Month==2)r.ResidentGroups["other_residents"]++;
                p.Regions.Add(rid,r);
            }
            if(i.Month==2 && i.Options.Parameters["test"].S("fault")=="forged-natural-training")p.Facts.Add(Training(i.Month));
            return p;
        }
        private static DomainPlan GeneralCensus(MonthInput i)
        {
            var plan=new DomainPlan();
            foreach(var rid in i.Opening.Regions.Keys)
            {
                var account=i.Accounts[rid];
                long initial=rid=="origin" && !i.Options.Parameters["test"].S("fault").StartsWith("zero-qualification",StringComparison.Ordinal)?8:0;
                long known=initial+account.N("skill_in/qualified")-account.N("skill_out/qualified");
                var r=new RegionSettlement{QualifiedWorkers=known};
                if(i.Opening.Metadata.N("qualification_transport_enabled")==1)
                {
                    r.ResidentGroups["qualified"]=known;
                    r.ResidentGroups["qualification_unknown"]=account.People-known;
                    if(i.Month==2 && i.Options.Parameters["test"].S("fault")=="bad-qualification")r.ResidentGroups["qualified"]++;
                }
                plan.Regions.Add(rid,r);
            }
            return plan;
        }
        private static DomainPlan Office(MonthInput i)
        {
            var p=new DomainPlan{State=i.State};
            var fault=i.Options.Parameters["test"].S("fault");
            bool funded=fault.StartsWith("funded-",StringComparison.Ordinal);
            if(funded && i.Month==1)
                p.Flows.Add(new FlowProposal{Kind="investment",Origin="treasury:p",Destination="origin",
                    Silver=2,Purpose="commission_review",Basis="district-board",Route=new List<string>{"fund"}});
            if(funded && i.Month==4)
            {
                var cash=i.Observations("region:origin","investment_settled").Single(o=>o.Values.S("purpose")=="commission_review");
                Verify(cash.Values.N("silver")==2 && i.Accounts["origin"].Silver==2,"Fixture requires settled silver");
                p.State.Row("selection/origin").Numbers["spent"]=2;
                p.OfficeHoursUsed["origin"]=2;
                p.ClericalHoursUsed["origin"]=1;
                var completion=Training(i.Month);
                completion.Refs.Add(cash.Id);
                p.Facts.Add(completion);
            }
            if(i.Month!=2)return p;
            // All remaining clerks in the origin work at the local office this month.
            long hired=i.Accounts["origin"].ClericalServiceWorkers;
            p.OfficeHoursUsed["origin"]=hired;
            p.ClericalHoursUsed["origin"]=hired;
            if(fault=="forged-certificate")
            {
                var v=new Record();v.Text["region"]="origin";v.Text["controller"]="p";v.Text["collector"]="p";v.Numbers["as_of"]=2;
                p.Signals.Add(new Signal{Sender="region:origin",Recipient="region:origin",Topic="regional_office_return",Values=v});
            }
            if(fault=="unpaid-training")p.Facts.Add(Training(i.Month));
            return p;
        }
        private static Fact Training(int month)
        {
            var f=new Fact{Topic="clerical_training_completed",Subject="origin",Basis="district/training/"+month};
            f.Numbers["trained"]=1;f.Numbers["as_of"]=month;f.Numbers["office_hours"]=2;f.Numbers["clerical_hours"]=1;
            f.Numbers["workers_used"]=2;f.Numbers["paid_sessions"]=2;f.Text["controller"]="p";f.Text["purpose"]="clerical_training";
            return f;
        }
        private static DomainPlan EconomyFixture(MonthInput i)
        {
            var p=new DomainPlan();string fault=i.Options.Parameters["test"].S("fault");
            if(i.Month==1)
            {
                var purposes=fault=="split" || fault=="zero-qualification-split" ? new[]{"batch_a","batch_b"} : fault=="split-reversed"
                    ? new[]{"batch_b","batch_a"} : new[]{"fixture_admission"};
                foreach(string purpose in purposes)
                    p.Flows.Add(new FlowProposal{Kind="migration",Origin="origin",Destination="host",People=40,
                        Purpose=purpose,Basis="one-origin-one-path",Route=new List<string>{"out"}});
            }
            if(i.Month==2)
            {
                if(i.Accounts["origin"].ClericalServiceWorkers!=0)throw new Exception("Occupied public shifts were offered to the market");
                if(fault=="double-shift")
                {
                    // An attempted edit of the callback's private input cannot enlarge the authority.
                    i.Accounts["origin"].ClericalServiceWorkers=10;
                    p.OfficeHoursUsed["origin"]=1;p.ClericalHoursUsed["origin"]=1;
                }
            }
            return p;
        }
        private static DomainPlan HistoryFixture(MonthInput i)
        {
            var p=new DomainPlan();
            if(i.Month==2 && i.Options.Parameters["test"].S("fault")=="wrong-office")
                p.ClericalHoursUsed["origin"]=1;
            return p;
        }
        private static World Open(string fault="",string save=null,bool sample=false,bool composition=true,bool transport=false)
        {
            var o=new WorldOptions{StartYear=1627,HistoryEnabled=false};
            if(composition)
            {
                o.Parameters["population_composition"]=new Record();o.Parameters["population_composition"].Numbers["enabled"]=1;
            }
            if(transport)
            {
                o.Parameters["qualification_transport"]=new Record();o.Parameters["qualification_transport"].Numbers["enabled"]=1;
            }
            if(sample)o.Parameters["population_composition"].Numbers["systematic_migration_sampling"]=1;
            o.Parameters["test"]=new Record();o.Parameters["test"].Text["fault"]=fault;
            if(fault=="unpaid-training" || fault=="funded-enabled" || fault=="funded-disabled" || fault=="forged-natural-training")
            {
                o.Parameters["regional_office"]=new Record();
                o.Parameters["regional_office"].Numbers["in_service_clerical_training"]=fault=="funded-disabled"?0:1;
            }
            var g=new Opening{StartYear=1627};g.Polities["p"]=new PolitySpec{Seat="host",TreasurySilver=2};
            foreach(string rid in new[]{"origin","host"})
                g.Regions[rid]=new RegionSpec{Id=rid,Polity="p",Controller="p",LegalPolity="p",People=rid=="origin"?12:4,Grain=20};
            g.Routes["out"]=new RouteSpec{Id="out",Origin="origin",Destination="host",Capacity=4,TravelDays=40};
            g.Routes["fund"]=new RouteSpec{Id="fund",Origin="host",Destination="origin",Capacity=4,TravelDays=1};
            var rules=new[]{new DomainRule("public","fixture",Initial,composition?Office:Idle),new DomainRule("environment","fixture",Initial,composition?Census:GeneralCensus),
                new DomainRule("history","fixture",Initial,HistoryFixture),new DomainRule("polities","fixture",Initial,Civil),
                new DomainRule("economy","fixture",Initial,EconomyFixture)};
            return save==null?new World(g,o,rules):World.Load(save,g,o,rules);
        }
        private static void Verify(bool value,string reason) { if(!value)throw new Exception(reason); }
        private static void CheckSystematicPhases()
        {
            var ids=new[]{"clerical","other_qualified","other_residents"};
            for(int total=1;total<=12;total++)
            for(int clerks=0;clerks<=total;clerks++)
            for(int general=0;general<=total-clerks;general++)
            {
                var census=new Dictionary<string,long>{{ids[2],total-clerks-general},{ids[0],clerks},{ids[1],general}};
                for(int count=0;count<=total;count++)
                {
                    var accumulated=new long[ids.Length];
                    for(int phase=0;phase<total;phase++)
                    {
                        var shares=ResidentGroupSampling.AtPhase(census,count,phase);
                        Verify(shares.Values.Sum()==count,"Sampling changed admitted population");
                        for(int i=0;i<ids.Length;i++)
                        {
                            long carried=shares[ids[i]];
                            Verify(carried>=0 && carried<=census[ids[i]],"A sampled group exceeded the source census");
                            accumulated[i]+=carried;
                        }
                    }
                    for(int i=0;i<ids.Length;i++)
                        Verify(accumulated[i]==count*census[ids[i]],"Exact all-phase expectation differs from proportional composition");
                }
            }
            var large=new Dictionary<string,long>{{ids[0],long.MaxValue-1},{ids[1],1},{ids[2],0}};
            var almostAll=ResidentGroupSampling.AtPhase(large,long.MaxValue-1,long.MaxValue-1);
            Verify(almostAll.Values.Sum()==long.MaxValue-1 && almostAll[ids[1]]<=1,"Phase multiplication overflowed");
            var zero=ids.ToDictionary(k=>k,k=>0L);
            Verify(ResidentGroupSampling.AtPhase(zero,0,0).Values.Sum()==0,"Empty census produced residents");

            var whole=Open(sample:true);whole.AdvanceTo(30);
            var split=Open("split",sample:true);split.AdvanceTo(30);
            var reverse=Open("split-reversed",sample:true);reverse.AdvanceTo(30);
            var ticket=whole.State.FlowPools.Values.Single(f=>f.Kind=="migration");
            var pieces=split.State.FlowPools.Values.Where(f=>f.Kind=="migration").ToList();
            var reversed=reverse.State;
            Verify(pieces.Count==2 && pieces.Sum(f=>f.People)==ticket.People,"Splitting invented capacity or lost an actual admission");
            foreach(string id in ids)
            {
                Verify(pieces.Sum(f=>f.PeopleGroups.TryGetValue(id,out var value)?value:0L)==
                    (ticket.PeopleGroups.TryGetValue(id,out var n)?n:0L),"Splitting altered origin composition");
                foreach(var part in pieces)
                    Verify(part.PeopleGroups.SequenceEqual(reversed.FlowPools[part.Id].PeopleGroups),"Proposal iteration changed a ticket");
            }
            var transit=split.Save();split.AdvanceTo(120);
            var loaded=Open("split",transit,true);loaded.AdvanceTo(120);
            Verify(loaded.Save()==split.Save(),"Restoring resampled a previously dispatched group");
        }
        private static void CheckMergedArrivalNotice(bool composition,bool transport,bool zeroQualified)
        {
            var world=Open(zeroQualified?"zero-qualification-split":"split",composition:composition,transport:transport);
            world.AdvanceTo(90);
            var state=world.State;
            var pools=state.FlowPools.Values.Where(p=>p.Kind=="migration").OrderBy(p=>p.Id,StringComparer.Ordinal).ToList();
            var pending=state.SignalPools.Values.Single(s=>s.Topic=="migration_arrived");
            Verify(pools.Count==2 && pools.All(p=>p.Status=="settled" && p.SettledMonth==3) &&
                   pending.Source=="region:origin" && pending.Recipient=="region:host" && pending.Status=="pending" &&
                   !world.Recall("region:host",3,"migration_arrived").Any(),"Arrival notice exposed before its delivery");
            world.AdvanceTo(120);
            var notice=world.Recall("region:host",4,"migration_arrived").Single();
            var expected=pools.SelectMany(p=>p.PeopleGroups).GroupBy(g=>g.Key)
                .ToDictionary(g=>"people_group/"+g.Key,g=>g.Sum(x=>x.Value),StringComparer.Ordinal);
            var actual=notice.Values.Numbers.Where(n=>n.Key.StartsWith("people_group/",StringComparison.Ordinal)).ToList();
            Verify(notice.Id==pending.Id && notice.ReceivedMonth==4 && notice.Values.Refs.SequenceEqual(pools.Select(p=>p.Id)) &&
                   notice.Values.N("people")==pools.Sum(p=>p.People) && actual.Count==expected.Count &&
                   actual.All(n=>n.Value>0 && expected.TryGetValue(n.Key,out var count) && n.Value==count) &&
                   (!(composition||transport) || actual.Sum(n=>n.Value)==notice.Values.N("people")) &&
                   !world.Recall("region:origin",4,"migration_arrived").Any(),"Merged notice differs from its settled migration pools");
        }
        private static void CheckGeneralQualificationTransport()
        {
            var world=Open(composition:false,transport:true);
            world.AdvanceTo(30);
            var dispatched=world.State;
            var move=dispatched.FlowPools.Values.Single(p=>p.Kind=="migration");
            long known=move.PeopleGroups["qualified"];
            Verify(move.People==4 && known>=2 && known<=3 && move.PeopleGroups["qualification_unknown"]==4-known &&
                   move.PeopleGroups.Count==2 && dispatched.Accounts["origin"].N("skill_out/qualified")==known &&
                   dispatched.Accounts["host"].N("skill_in/qualified")==0,"Unbacked general qualifications on departure");
            var transit=world.Save();world.AdvanceTo(90);
            var arrival=world.State;
            Verify(arrival.Accounts["host"].N("skill_in/qualified")==known && arrival.Batches[3].Regions["host"].QualifiedWorkers==0,
                "Arriving qualification was lost or used in the previous planning window");
            world.AdvanceTo(120);
            var end=world.State;
            Verify(end.Batches[4].Regions["host"].QualifiedWorkers==known && end.Batches[4].Regions["origin"].QualifiedWorkers==8-known &&
                   end.Batches[4].Regions["host"].ClericalServiceWorkers==0,"General training created a profession or was counted twice");
            var rebuilt=Open(save:transit,composition:false,transport:true);rebuilt.AdvanceTo(120);
            Verify(rebuilt.Save()==world.Save(),"Qualification transport resampled the in-transit group");
            foreach(var scenario in new[]{("uncounted",false,false),("zero-qualification",false,true),("three-buckets",true,true)})
            {
                var other=Open(scenario.Item1,composition:scenario.Item2,transport:scenario.Item3);other.AdvanceTo(30);
                var same=other.State.FlowPools.Values.Single(p=>p.Kind=="migration");
                Verify(same.People==move.People && !same.PeopleGroups.ContainsKey("qualified"),"Unqualified flow or competing profile created credentials");
                Verify(scenario.Item2?same.PeopleGroups.ContainsKey("clerical"):
                    scenario.Item3?same.PeopleGroups["qualification_unknown"]==4:same.PeopleGroups.Count==0,"Incorrect active qualification profile");
            }
            var bad=Open("bad-qualification",composition:false,transport:true);bad.AdvanceTo(30);var before=bad.Save();
            try {bad.AdvanceTo(60);}
            catch(InvalidOperationException ex) when(ex.Message.Contains("qualification census"))
            {Verify(bad.Save()==before,"Invalid census changed the closed month");return;}
            throw new Exception("An inconsistent qualification census was admitted");
        }
        public static void Run()
        {
            CheckGeneralQualificationTransport();
            CheckMergedArrivalNotice(false,true,false);
            CheckMergedArrivalNotice(false,true,true);
            CheckMergedArrivalNotice(true,true,false);
            CheckMergedArrivalNotice(false,false,false);
            CheckSystematicPhases();
            var w=Open();w.AdvanceTo(30);var s=w.State;var move=s.FlowPools.Values.Single(p=>p.Kind=="migration");
            Verify(move.People==4 && move.PeopleGroups.Values.Sum()==4 && move.PeopleGroups["clerical"]>0 &&
                   move.PeopleGroups["other_qualified"]>0,"Actual movement was not bounded by shared route capacity");
            Verify(s.Accounts["origin"].People==8 && s.Accounts["host"].People==4 && s.Accounts["host"].N("skill_in/clerical")==0,
                "In-transit clerks became local at the destination");
            var checkpoint=w.Save();w.AdvanceTo(60);
            Verify(w.State.Batches[2].ClericalHoursUsed["origin"]==4-move.PeopleGroups["clerical"],"Departed clerk worked locally");
            w.AdvanceTo(90);s=w.State;
            Verify(s.Accounts["host"].People==8 && s.Accounts["host"].N("skill_in/clerical")==move.PeopleGroups["clerical"] &&
                   s.Batches[3].Regions["host"].ClericalServiceWorkers==0,"Arrival acted in its own planning window");
            w.AdvanceTo(120);var seen=w.Recall("region:host",4,"migration_arrived").Single();
            Verify(w.State.Batches[4].Regions["host"].ClericalServiceWorkers==move.PeopleGroups["clerical"] &&
                   seen.Values.N("people_group/clerical")==move.PeopleGroups["clerical"],"No confirmed local capability next period");
            var terminal=w.Save();w.AdvanceTo(120);Verify(w.Save()==terminal,"Duplicate cutoff duplicated the arrival");
            var loaded=Open(save:checkpoint);loaded.AdvanceTo(120);Verify(loaded.Save()==terminal,"In-transit skill composition diverged after restore");
            foreach(var item in new[]{("census","skill census"),("wrong-office","Only a staffed local office"),
                        ("double-shift","shared shift"),("forged-certificate","appointed local registrar"),("unpaid-training","settled board sessions"),("forged-natural-training","Only the local office")})
            {
                var bad=Open(item.Item1);bad.AdvanceTo(30);var prior=bad.Save();
                try {bad.AdvanceTo(60);}
                catch(InvalidOperationException e) when(e.Message.Contains(item.Item2))
                {Verify(bad.Day==30 && bad.Save()==prior,"Rejected batch changed the previously closed world");continue;}
                throw new Exception("Expected rejection for "+item.Item1);
            }
            var enabled=Open("funded-enabled");
            enabled.AdvanceTo(120);
            Verify(enabled.State.Batches[4].Facts["public"].Count(f=>f.Topic=="clerical_training_completed")==1,
                "An explicitly authorized and funded district training did not settle");
            foreach(var fault in new[]{"funded-disabled","funded-unspecified"})
            {
                var bad=Open(fault);
                bad.AdvanceTo(90);
                var checkpointBeforeTraining=bad.Save();
                try {bad.AdvanceTo(120);}
                catch(InvalidOperationException e) when(e.Message.Contains("explicit district training authorization"))
                {
                    Verify(bad.Day==90 && bad.Save()==checkpointBeforeTraining,"Training rejection changed prior payments or residents");
                    continue;
                }
                throw new Exception("Funded training settled without permission: "+fault);
            }
        }
    }
}
