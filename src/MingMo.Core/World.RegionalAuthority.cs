using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Nature;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private bool HasPopulationPostings(Batch batch) =>
            rules["environment"].PublishesPopulationReceipts ||
            batch.Facts["environment"].Any(f=>f.Topic=="region_environment_settled" &&
                (f.Numbers.ContainsKey("births") || f.Numbers.ContainsKey("deaths")));

        private void PreviousRegionalOutcomes(MonthInput input,string domain)
        {
            if(state.Month==0)return;
            var previous=state.Batches[state.Month];
            var prior=previous.Facts;
            // A compatibility environment may never have published population
            // receipts. Once a batch declares life postings, verify the full cut.
            if(domain=="environment" && HasPopulationPostings(previous))
                input.PreviousFacts[CommittedGroupLife.EnvironmentInput]=
                    CommittedGroupLife.ForEnvironment(previous,state.FlowPools);
            if(domain=="public")
                input.PreviousFacts["environment"]=WorldSave.Copy(prior["environment"].Where(f=>
                    f.Topic=="region_environment_settled"||f.Topic=="region_social_settled"||
                    f.Topic=="group_pressure").ToList());
            if(domain=="history"||domain=="environment"||domain=="economy")
                input.PreviousFacts["public"]=WorldSave.Copy(prior["public"].Where(f=>f.Topic=="local_recovery_completed" ||
                    domain=="environment" && CompositionEnabled && f.Topic=="clerical_training_completed").ToList());
        }

        // A rejected amount stays in the treasury. Only a posted pool changes custody.
        private void RecordAppropriations(WorldState draft,Batch batch,DomainPlan plan,SortedDictionary<string,long> room)
        {
            var grants=plan.Flows.Where(f=>f.Kind=="investment").GroupBy(f=>
                Key("flow",Number(batch.Month),f.Kind,f.Origin,f.Destination,f.Purpose,string.Join("|",f.Route),f.Basis,f.Authorization));
            foreach(var group in grants)
            {
                var grant=group.First();
                long requested=group.Sum(f=>f.Silver);
                draft.FlowPools.TryGetValue(group.Key,out var pool);
                long sent=pool?.Silver??0;
                var fact=new Fact {Topic="appropriation_disposition",Subject=grant.Destination,Basis=grant.Basis};
                fact.Text["origin"]=grant.Origin;
                fact.Text["purpose"]=grant.Purpose;
                fact.Numbers["proposed"]=requested;
                fact.Numbers["dispatched"]=sent;
                fact.Numbers["returned"]=requested-sent;
                if(pool!=null)fact.Refs.Add(pool.Id);
                if(sent>0)
                {
                    var proposal=plan.Facts.FirstOrDefault(f=>f.Topic=="public_appropriation_proposed" &&
                        f.Subject==grant.Destination && f.Basis==grant.Basis && f.S("purpose")==grant.Purpose &&
                        "treasury:"+f.S("polity")==grant.Origin);
                    if(proposal!=null)
                    {
                        var budget=draft.Domains["public"].Row("budget/"+proposal.S("polity"));
                        PublicWorks.CommitAllocation(budget,proposal,batch.Month);
                    }
                }
                if(sent<requested)
                {
                    bool competent=draft.Jurisdictions.TryGetValue(grant.Destination,out var j) &&
                        (grant.Origin=="treasury:"+j.Controller || grant.Origin=="treasury:"+j.Collector);
                    fact.Text["reason"]=!competent?"authority_changed":
                        HireLegs(grant.Route).Any(blocked.Contains)?"route_closed":
                        HireLegs(grant.Route).Any(e=>!room.TryGetValue(e,out var slots) || slots==0)?"route_capacity":"unfunded_or_invalid";
                }
                batch.Facts["public"].Add(fact);
            }
        }

        private void AddProvisionClaims(WorldState draft,Batch batch,SortedDictionary<string,DomainPlan> plans,List<Claim> claims,SortedDictionary<string,long> room)
        {
            if(plans.Any(x=>x.Key!="polities"&&x.Value.Provisions.Count>0))
                throw new InvalidOperationException("Only a cabinet may allocate a provision");
            var seen=new HashSet<string>(StringComparer.Ordinal);
            bool enabled=!options.Parameters.TryGetValue("strategic",out var settings)||settings.N("provision_enabled",1)!=0;
            foreach(var p in plans["polities"].Provisions)
            {
                if(!seen.Add(p.Polity)||!opening.Polities.ContainsKey(p.Polity)||
                    !opening.Regions.TryGetValue(p.Target,out var site)||!opening.Regions.ContainsKey(p.Region)||
                    (p.Posture!="stand_guard"&&p.Posture!="press_claim")||p.Grain<=0||p.Silver<=0)
                    throw new InvalidOperationException("Invalid cabinet, place, purpose or duplicate provision");
                if(p.TermMonths<1||p.PledgeRenewal&&p.Posture!="stand_guard")
                    throw new InvalidOperationException("Invalid service term or renewal pledge");
                if(!enabled||!CanRenew(p,batch.Month))continue;
                if(!opening.Polities[p.Polity].Active&&(!state.Domains["polities"].Rows.TryGetValue("cabinet/"+p.Polity,out var cabinet)||
                        cabinet.N("active")==0))continue;
                if(state.Jurisdictions[p.Region].Controller!=p.Polity||draft.Jurisdictions[p.Region].Controller!=p.Polity)continue;
                var holder=state.Jurisdictions[p.Target];
                if(p.Posture=="stand_guard"?holder.Controller!=p.Polity:
                    holder.Controller==p.Polity||!(site.Claimants.Contains(p.Polity)||holder.LegalPolity==p.Polity))continue;
                var report=Received(p.Basis,"regional_return","polity:"+p.Polity,batch.Month);
                if(report==null||report.Source!="region:"+p.Region||report.Values.S("region")!=p.Region||
                    report.Values.S("controller")!=p.Polity||report.Values.N("grain")<=0)continue;
                // The cabinet may plan from an older return; actual custody is
                // rechecked locally. Money and grain share the ordinary clearing.
                long ratio=Gcd(p.Grain,p.Silver);
                long grainUnit=p.Grain/ratio, lots=ratio;
                lots=Math.Min(lots,report.Values.N("grain")/grainUnit);
                if(lots==0)continue;
                // Each funded grain unit pays for one equivalent outbound service place.
                // Ordinary goods, returning payments and migration use this same corridor.
                var usable=opening.Routes.Where(e=>atlas==null?!blocked.Contains(e.Key)&&room[e.Key]>=grainUnit:
                    CanHireFrom(e.Value,p.Region,room,CloseAt(batch.Month*30L),grainUnit));
                var path=new Economy.Roads(usable.Select(e=>(e.Key,e.Value.Origin,e.Value.Destination,e.Value.TravelDays)))
                    .Find(p.Region,p.Target);
                if(path==null)continue;
                var order=new FlowProposal{Kind="provision",Origin=p.Region,Destination="treasury:"+p.Polity,
                    Purpose=p.Posture,Basis=p.Basis,Priority=30,Route=path.Edges.ToList()};
                claims.Add(new Claim{Order=order,Provision=p,Identity=Key("provision",p.Polity,p.Region,p.Target),
                    Target=lots,Grain=grainUnit,Silver=p.Silver/ratio,Days=checked((int)path.Days)});
            }
        }

        private void SettleProvision(WorldState draft,Batch batch,Claim claim,long grain,long silver)
        {
            var p=claim.Provision;var a=draft.Accounts[p.Region];
            a.Silver=checked(a.Silver+silver);
            a.Consumed=checked(a.Consumed+grain);a.ProvisionConsumed=checked(a.ProvisionConsumed+grain);
            var done=new ProvisionSettlement{Id=Key("provision",Number(batch.Month),p.Polity,p.Region,p.Target),
                Treasury="treasury:"+p.Polity,Region=p.Region,Target=p.Target,Polity=p.Polity,Posture=p.Posture,
                Basis=p.Basis,Grain=grain,Silver=silver,TermMonths=p.TermMonths,PledgeRenewal=p.PledgeRenewal,RenewalOf=p.RenewalOf};
            batch.Provisions.Add(done);
            var data=new Record();
            data.Text["polity"]=p.Polity;data.Text["source_region"]=p.Region;data.Text["region"]=data.Text["target"]=p.Target;
            data.Text["posture"]=p.Posture;data.Text["basis"]=p.Basis;data.Text["observation_key"]=done.Id;
            FlowPool access=null;
            if(p.Region!=p.Target)
            {
                access=AddPool(draft,batch,"service_access",p.Region,p.Target,claim.Order.Route,new List<string>(),
                    0,0,0,claim.Days,p.Posture,done.Id,0);
                access.Load=grain;
            }
            var term=OpenService(draft,batch,done,access);
            data.Text["transit_pool"]=term.TransitPool;
            data.Numbers["first_work_month"]=term.FirstWorkMonth;
            data.Text["service_id"]=done.Id;data.Text["renewal_of"]=p.RenewalOf;
            data.Numbers["term_months"]=p.TermMonths;data.Numbers["pledged"]=p.PledgeRenewal?1:0;
            data.Numbers["through_month"]=term.ThroughMonth;data.Numbers["renewal_due_month"]=term.RenewalDueMonth;
            data.Numbers["units"]=grain;data.Numbers["cost"]=silver;data.Numbers["as_of"]=batch.Month;data.Refs.Add(done.Id);
            foreach(string recipient in new[]{"polity:"+p.Polity,"region:"+p.Target})
                AddSignal(draft,batch,new Signal{Topic="muster_ready",Sender="polity:"+p.Polity,Recipient=recipient,Values=data},
                    true,p.Region);
        }

        private void ValidateJurisdictions(DomainPlan plan,int month)
        {
            foreach(var pair in plan.Jurisdictions)
            {
                var next=pair.Value;var old=state.Jurisdictions[pair.Key];
                if(next.Region!=pair.Key||next.LegalPolity!=old.LegalPolity||!opening.Polities.ContainsKey(next.Collector)||
                    !opening.Polities.ContainsKey(next.Controller))throw new InvalidOperationException("Invalid local or legal jurisdiction");
                next.CollectorSince=old.CollectorSince;next.ControllerSince=old.ControllerSince;
                if(next.Collector!=old.Collector)
                {
                    var choice=Decision(plan,"aggregate_collector_changed",pair.Key,old.Collector,next.Collector);
                    if(choice==null||!choice.Refs.Any(id=>SeenLocalSupport(id,pair.Key,next.Collector,month)))
                        throw new InvalidOperationException("Fiscal commission requires locally received, settled support");
                    next.CollectorSince=month;
                }
                if(next.Controller==old.Controller)continue;
                var contest=Decision(plan,"aggregate_contested_control",pair.Key,old.Controller,next.Controller);
                if(contest!=null)
                {
                    var backing=contest.Refs.Select(id=>Received(id,"muster_ready","region:"+pair.Key,month))
                        .Where(o=>o!=null&&o.Values.S("target")==pair.Key&&o.Values.S("polity")==next.Controller&&
                            o.Values.S("posture")=="press_claim"&&o.Values.N("units")>0&&o.Values.N("cost")>0&&
                            o.SourceMonth>=old.ControllerSince).ToList();
                    var funded=new HashSet<string>(backing.Select(o=>o.Values.S("service_id")),StringComparer.Ordinal);
                    bool staffed=contest.Refs.Select(id=>Received(id,"service_performed","region:"+pair.Key,month)).Any(o=>
                        o!=null&&o.Values.S("target")==pair.Key&&o.Values.S("polity")==next.Controller&&
                        o.Values.N("units")>0&&funded.Contains(o.Values.S("service_id"))&&
                        state.ServiceAccounts.TryGetValue(o.Values.S("service_id"),out var service)&&
                        service.ArrivedMonth>0&&service.ArrivedMonth<=o.SourceMonth);
                    if(!staffed)throw new InvalidOperationException("Actual control requires a local report of work on the funded service");
                }
                else
                {
                    var office=Decision(plan,"aggregate_administration_changed",pair.Key,old.Controller,next.Controller);
                    string pid=next.Controller,region=pair.Key;
                    var receipt=state.Known.TryGetValue(Key("region:"+region,"fiscal_capacity","polity:"+pid,""),out var note)?note:null;
                    if(office==null||next.Collector!=pid||receipt==null||receipt.ReceivedMonth>=month||
                        !receipt.Values.Refs.Intersect(office.Refs).Any(id=>IsSettledTax(id,region,pid,Math.Max(next.CollectorSince,old.ControllerSince))))
                        throw new InvalidOperationException("Administration requires a known tax receipt from its current term");
                }
                next.ControllerSince=month;
            }
        }

        private bool ValidateStrategicReport(WorldState draft,Batch batch,string domain,Signal s)
        {
            string owner;
            switch(s.Topic)
            {
                case "regional_offer":case "regional_return":case "treasury_statement":case "market_registration":case "migration_host_response":owner="economy";break;
                case "diplomatic_offer":case "diplomatic_reply":case "civil_alignment":case "fiscal_capacity":owner="polities";break;
                case "group_pressure":owner="environment";break;
                case "local_recovery_return":owner="public";break;
                case "regional_crisis_assessment":case "regional_recovery_assessment":owner="history";break;
                default:return false;
            }
            if(owner!=domain)throw new InvalidOperationException("Unauthorized aggregate report: "+s.Topic);
            var v=s.Values;string rid=v.S("region"),pid=v.S("polity");
            if(s.Topic=="diplomatic_offer"||s.Topic=="diplomatic_reply")
            {
                if(s.Sender==s.Recipient||!s.Sender.StartsWith("polity:",StringComparison.Ordinal)||
                    !s.Recipient.StartsWith("polity:",StringComparison.Ordinal)||
                    !opening.Polities.ContainsKey(s.Sender.Substring(7))||!opening.Polities.ContainsKey(s.Recipient.Substring(7)))
                    throw new InvalidOperationException("Diplomatic reports require two distinct political actors");
                if(s.Topic=="diplomatic_reply")
                {
                    var proposal=v.Refs.Count==0?null:Received(v.Refs[0],"diplomatic_offer",s.Sender,batch.Month);
                    if(proposal==null||proposal.Source!=s.Recipient)
                        throw new InvalidOperationException("Cannot reply before a counterparty's offer is delivered");
                    if(draft.SignalPools.Values.Any(o=>o.Topic=="diplomatic_reply"&&o.Source==s.Sender&&o.Recipient==s.Recipient&&
                        (o.Status=="received"||o.Status=="pending")&&o.Values.Refs.FirstOrDefault()==proposal.Id))
                        throw new InvalidOperationException("Diplomatic offer already answered");
                }
                return true;
            }
            if(s.Topic=="regional_offer")
            {
                if(s.Sender!="region:"+rid || !opening.Regions.ContainsKey(rid) ||
                    !s.Recipient.StartsWith("region:",StringComparison.Ordinal) ||
                    !opening.Regions.ContainsKey(s.Recipient.Substring(7)) || s.Recipient==s.Sender ||
                    v.N("as_of")!=batch.Month || v.N("host_places")<0)
                    throw new InvalidOperationException("A market offer must be signed by its issuing region");
                return true;
            }
            if(s.Topic=="market_registration")
            {
                if(s.Sender!="region:"+rid||s.Recipient!=s.Sender||!draft.Jurisdictions.TryGetValue(rid,out var j)||
                    v.S("controller")!=j.Controller||v.S("collector")!=j.Collector||
                    !batch.EconomyOfficeHoursUsed.TryGetValue(rid,out var hours)||hours<1||
                    v.S("kind")!="wholesale_license"||v.N("as_of")!=batch.Month||
                    v.N("effective_from")<=batch.Month||v.N("valid_until")<v.N("effective_from")||v.Refs.Count<2)
                    throw new InvalidOperationException("Market registration lacks local authority, staff or effective period");
                var local=Received(v.Refs[0],"regional_return",s.Sender,batch.Month);
                var offer=Received(v.Refs[1],"regional_offer",s.Sender,batch.Month);
                if(local==null||local.Source!=s.Sender||offer==null||offer.Source==s.Sender)
                    throw new InvalidOperationException("Market registration requires received local and external returns");
                return true;
            }
            if(s.Topic=="group_pressure"&&(s.Sender!="region:"+rid||s.Recipient!=s.Sender||!opening.Regions.ContainsKey(rid)))
                throw new InvalidOperationException("Population pressure is first observed in its own district");
            if(s.Topic=="treasury_statement")
            {
                if(s.Sender!="treasury:"+pid||s.Recipient!="polity:"+pid||
                    !batch.OpeningBalances.TryGetValue(s.Sender,out var a)||v.N("available_silver",-1)!=a.Silver)
                    throw new InvalidOperationException("Cabinet statement must match its own opening balance");
                return true;
            }
            if(s.Topic=="fiscal_capacity")
            {
                string receiver="polity:"+pid;
                var received=state.Known.TryGetValue(Key(receiver,"tax_arrived","region:"+rid,""),out var note)?note:null;
                if(s.Sender!=receiver||s.Recipient!="region:"+rid||received==null||received.ReceivedMonth>=batch.Month||
                    received.SourceMonth!=v.N("fiscal_month")||received.Values.N("amount")!=v.N("tax_received")||
                    !v.Refs.Any()||!new HashSet<string>(v.Refs,StringComparer.Ordinal).SetEquals(received.Values.Refs)||
                    received.Values.N("latest_departure_month",-1)<1||
                    v.N("latest_departure_month",received.Values.N("latest_departure_month"))!=received.Values.N("latest_departure_month"))
                    throw new InvalidOperationException("Fiscal confirmation lacks its own settled and received tax return");
                v.Numbers["latest_departure_month"]=received.Values.N("latest_departure_month");
                return true;
            }
            if(s.Topic=="civil_alignment"||s.Topic=="regional_return"||s.Topic=="local_recovery_return")
            {
                if(!draft.Jurisdictions.TryGetValue(rid,out var j)||s.Sender!="region:"+rid||
                    v.S("controller")!=j.Controller||s.Topic!="local_recovery_return"&&v.S("collector")!=j.Collector)
                    throw new InvalidOperationException("Regional statement disagrees with its actual local jurisdiction");
                if(AssetsEnabled && s.Topic=="local_recovery_return" && v.N("hosting_places")!=0)
                    ValidateReceptionWork(draft,batch,s);
                if(s.Topic=="civil_alignment")CabinetOpportunities.ValidateRelay(s,batch.Month,Received);
                if(s.Topic=="local_recovery_return"&&s.Recipient!=s.Sender&&s.Recipient!="polity:"+j.Controller)
                    throw new InvalidOperationException("Invalid recovery audience");
            }
            return true;
        }

        private static Fact Decision(DomainPlan plan,string topic,string region,string former,string polity)
        {
            return plan.Facts.SingleOrDefault(f=>f.Subject==region&&f.Topic==topic&&f.S("former")==former&&f.S("polity")==polity);
        }

        private bool SeenLocalSupport(string id,string region,string polity,int month)
        {
            if(!state.FlowPools.TryGetValue(id,out var pool)||pool.Kind!="relief"||pool.Destination!=region||
                pool.Origin!="treasury:"+polity||pool.Status!="settled"||pool.Silver<=0)return false;
            var note=Received(Key("stat",Number(pool.SettledMonth),pool.Origin,"region:"+region,"relief_arrived",pool.Purpose),
                "relief_arrived","region:"+region,month);
            return note!=null&&note.Values.Refs.Contains(id);
        }

        private bool IsSettledTax(string id,string region,string polity,int since)
        {
            return state.FlowPools.TryGetValue(id,out var pool)&&pool.Kind=="tax"&&pool.Status=="settled"&&pool.Silver>0&&
                pool.StartMonth>=since&&pool.Origin==region&&pool.Destination=="treasury:"+polity;
        }
    }
}
