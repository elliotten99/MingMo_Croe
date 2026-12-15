using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Nature;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string CustodyTopic="beneficiary_residence";
        private static bool IsBeneficiary(Account a) => a.S("account_type")=="employment_beneficiary";
        private static string TrialSite(Account a) => a.S("custody_region",a.Location);
        private static bool QuoteDue(Account a,long day) =>
            a.N("food_quote_day",a.N("day"))==day-1;

        // The region's migration and mortality budgets are already fixed at this
        // point. Split a small, disjoint set of actual workers from the residual
        // ordinary adult group. A lost signal alone is never a departure.
        private static Account[] SampleHolders(IEnumerable<Account> source,long exposed,long taken,
            long seed,string region,int month,string eventKey)
        {
            var members=source.OrderBy(x=>x.S("custody_key"),StringComparer.Ordinal).ToArray();
            if(taken<0 || taken>exposed || exposed<members.Length)
                throw new InvalidOperationException("Personal exposure exceeds the resident census");
            if(taken==0 || members.Length==0)return Array.Empty<Account>();
            var sizes=members.ToDictionary(w=>w.S("custody_key"),w=>1L,StringComparer.Ordinal);
            sizes.Add("remainder",exposed-members.Length);
            var order=members.Select(w=>w.S("custody_key")).Append("remainder").ToArray();
            var sample=ResidentGroupSampling.Draw(sizes,taken,seed,region,month,"beneficiary/"+eventKey,order);
            return members.Where(w=>sample[w.S("custody_key")]==1).ToArray();
        }

        private static string IdentityOf(WorldState state,Account wallet)
        {
            var first=state.FlowPools[wallet.S("ticket")];
            return WorldSave.Digest("employed-adult",first.Origin,first.Destination,first.StartMonth,
                first.SettledMonth,first.Purpose,first.Route,wallet.N("day"));
        }

        private static long OrdinaryOn(Batch batch,string id) =>
            batch.Facts.TryGetValue("migration_progress",out var trips)?
                trips.Where(f=>f.S("kind")=="other" && f.S("ticket")==id && f.Refs.Contains(id))
                    .Sum(f=>f.N("count")):0;

        // Location remains the issuing ledger. Custody follows one actual unit
        // on a settled trip. A beneficiary account never carries census people.
        private static void RecordCustody(WorldState d,Batch b,Account w,string site,string outcome,
            long exposed,long departures,long deaths,string journey="",long packed=0)
        {
            var a=d.Accounts[site];
            var f=new Fact {Topic=CustodyTopic,Subject=site,Basis=Key("custody",w.Id,Number(b.Month)),
                Text={["recipient"]=w.Id,["ticket"]=w.S("ticket"),["outcome"]=outcome,
                    ["previous"]=w.S("custody_receipt"),["journey"]=journey,["method"]="adult_draw_v1",
                    ["anchor"]=w.S("custody_key"),["grain_site"]=w.S("grain_site")},
                Numbers={["day"]=b.CutoffExclusive,["adults"]=exposed,["outbound_adults"]=departures,
                    ["adult_deaths"]=deaths,["packed"]=packed,["grain"]=w.Grain,["silver"]=w.Silver,
                    ["observed_out"]=a.MigrationOut,["observed_dead"]=a.Deaths},
                Refs={w.S("agreement"),w.S("received_in_person")} };
            if(f.S("previous")!="")f.Refs.Add(f.S("previous"));
            if(journey!="")f.Refs.Add(journey);
            Journal(b,f);
            w.Text["custody_status"]=outcome;
            w.Text["custody_region"]=site;
            w.Text["custody_receipt"]=f.Basis;
            w.Text["custody_journey"]=journey;
            w.Numbers["custody_day"]=b.CutoffExclusive;
            w.Numbers["custody_out"]=a.MigrationOut;
            w.Numbers["custody_dead"]=a.Deaths;
            if(outcome!="resident")
            {
                w.Numbers["trial_carry"]=0;
                w.Numbers["trial_present"]=0;
            }
        }

        private long PackPrivateGrain(Account wallet,FlowPool trip,SortedDictionary<string,long> room)
        {
            // Grain stays in the same owner's stock. Debit real additional
            // corridor load, or leave the lot at its old physical location.
            if(wallet.Grain<=0 || wallet.S("grain_site")!=trip.Origin)return 0;
            var edges=HireLegs(trip.Route).GroupBy(HireKey)
                .ToDictionary(g=>g.Key,g=>checked(wallet.Grain*g.Count()));
            if(edges.Count==0 || edges.Any(e=>room[e.Key]<e.Value) ||
                SectionRoom(room,trip.Route)<wallet.Grain)return 0;
            foreach(var p in edges)DebitCorridor(room,p.Key,p.Value);
            trip.Load=checked(trip.Load+wallet.Grain);
            wallet.Text["grain_site"]=trip.Id;
            if(UsesWorldDay)
            {
                wallet.Numbers["passage_private_start"]=wallet.N("trial_carry");
                wallet.Numbers["passage_private_used"]=0;
            }
            return wallet.Grain;
        }

        private static bool ValidCustody(WorldState d)
        {
            var wallets=d.Accounts.Values.Where(IsBeneficiary).ToDictionary(w=>w.Id,StringComparer.Ordinal);
            var last=new Dictionary<string,Fact>(StringComparer.Ordinal);
            var current=new Dictionary<string,string>(StringComparer.Ordinal);
            var reserved=new HashSet<string>(StringComparer.Ordinal);
            foreach(var b in d.Batches.Values)
            {
                if(!b.Facts.TryGetValue("settlement",out var rows))continue;
                foreach(var f in rows.Where(f=>f.Topic==CustodyTopic))
                {
                    if(!wallets.TryGetValue(f.S("recipient"),out var w) || !reserved.Add(f.Basis) ||
                        f.Basis!=Key("custody",w.Id,Number(b.Month)) || f.N("day")!=b.CutoffExclusive ||
                        f.S("anchor")!=w.S("custody_key") || f.S("anchor")!=IdentityOf(d,w) ||
                        f.S("ticket")!=w.S("ticket") || !f.Refs.Contains(w.S("agreement")) ||
                        !f.Refs.Contains(w.S("received_in_person")) || w.N("beneficiary_count")!=1 ||
                        f.N("grain")<0 || f.N("silver")<0 || f.N("packed")<0 || f.N("packed")>f.N("grain"))
                        return false;
                    last.TryGetValue(w.Id,out var prior);
                    if(f.S("previous")!=(prior?.Basis??"") || prior!=null && !f.Refs.Contains(prior.Basis))return false;
                    if(prior==null)
                    {
                        if(w.N("day")!=b.CutoffExclusive || f.Subject!=w.Location)return false;
                        current[w.Id]=w.S("ticket");
                    }
                    else if(prior.S("outcome")=="resident")
                    {
                        if(prior.Subject!=f.Subject || prior.N("day")+30!=b.CutoffExclusive)return false;
                    }
                    else if(prior.S("outcome")=="transit")
                    {
                        if(f.S("outcome")!="resident" || f.S("journey")!=prior.S("journey") ||
                            !b.SettledFlows.Contains(f.S("journey")) ||
                            !d.FlowPools.TryGetValue(f.S("journey"),out var trip) ||
                            trip.Destination!=f.Subject || trip.Status!="settled" || trip.SettledMonth!=b.Month)return false;
                        current[w.Id]=trip.Id;
                    }
                    else return false;
                    if(f.S("outcome")=="transit")
                    {
                        if(!b.PostedFlows.Contains(f.S("journey")) ||
                           !d.FlowPools.TryGetValue(f.S("journey"),out var trip) || trip.Origin!=f.Subject ||
                           trip.Kind!="migration" || trip.StartMonth!=b.Month || OrdinaryOn(b,trip.Id)<1 ||
                           !b.Facts.TryGetValue(ResidentArrivalPresence.DirectedDepartureTopic,out var events) ||
                           events.Count(e=>e.S("outbound_flow")==trip.Id && e.S("ticket")==current[w.Id] &&
                                e.Refs.Contains(f.Basis))!=1)return false;
                    }
                    else if(f.S("outcome")!="resident" && f.S("outcome")!="estate" && f.S("outcome")!="unresolved")
                        return false;
                    last[w.Id]=f;
                }
            }
            foreach(var w in wallets.Values)
            {
                if(!last.TryGetValue(w.Id,out var end))
                {
                    if(w.S("custody_status")!="" || w.S("custody_receipt")!="" ||
                        w.S("custody_region")!="" || w.S("custody_key")!="")return false;
                    continue;
                }
                if(end.Basis!=w.S("custody_receipt") || end.Subject!=TrialSite(w) ||
                    end.S("outcome")!=w.S("custody_status") || end.S("journey")!=w.S("custody_journey") ||
                    current[w.Id]!=w.S("custody_ticket") || end.N("day")!=w.N("custody_day") ||
                    end.N("observed_out")!=w.N("custody_out") || end.N("observed_dead")!=w.N("custody_dead") ||
                    (end.S("outcome")=="resident" && end.N("day")!=30L*d.Month) ||
                    (end.S("outcome")=="transit" && d.FlowPools[end.S("journey")].Status!="in_transit" &&
                     !PendingFreightIntake(d,end.S("journey"))))return false;
                long spent=w.N("provision/day")>end.N("day")?w.N("provision/silver_spent"):0;
                long bought=w.N("provision/day")>end.N("day")?w.N("provision/grain_bought"):0;
                long eaten=w.N("meal/day")>end.N("day")?w.N("meal/grain_eaten"):0;
                if(w.N("passage_private_day")>end.N("day"))
                {
                    if(end.S("outcome")!="transit" || end.S("journey")!=w.S("grain_site") ||
                        w.N("passage_private_used")<=0 || w.N("passage_private_used")>end.N("packed"))return false;
                    eaten=checked(eaten+w.N("passage_private_used"));
                }
                if(w.Silver!=end.N("silver")-spent || w.Grain!=end.N("grain")+bought-eaten ||
                    (w.Grain>0 && w.S("grain_site")!=(bought>0?end.Subject:end.S("grain_site"))))return false;
            }
            return true;
        }

        private void CloseBeneficiaryCustody(WorldState d,Batch b,SortedDictionary<string,long> room)
        {
            if(!CompositionEnabled && !QualificationTransportEnabled)return;
            var wallets=d.Accounts.Values.Where(IsBeneficiary).ToArray();
            if(wallets.Length==0)return;
            var oldTransit=wallets.Where(w=>w.S("custody_status")=="transit").ToArray();
            foreach(var w in wallets.Where(w=>w.N("day")==b.CutoffExclusive))
            {
                var arrival=d.FlowPools[w.S("ticket")];
                if(w.N("beneficiary_count")!=1 ||
                   OrdinaryOn(d.Batches[arrival.StartMonth],arrival.Id)==0 ||
                   wallets.Any(x=>x!=w && x.S("custody_key")!="" &&
                   (x.S("ticket")==arrival.Id || x.S("custody_ticket")==arrival.Id)))continue;
                w.Text["custody_key"]=IdentityOf(d,w);
                w.Text["custody_ticket"]=arrival.Id;
                w.Text["custody_status"]="resident";
            }

            var local=wallets.Where(w=>w.S("custody_status")=="resident");
            foreach(var group in local.GroupBy(TrialSite).OrderBy(g=>g.Key,StringComparer.Ordinal))
            {
                var social=b.Facts["environment"].Single(f=>f.Topic=="region_social_settled" && f.Subject==group.Key);
                long survived=social.N("ordinary_adults_after"),dead=social.N("ordinary_adult_deaths");
                long enrolled=social.N("enrolled");
                var old=group.Where(w=>w.N("day")<b.CutoffExclusive).ToList();
                var fresh=group.Where(w=>w.N("day")==b.CutoffExclusive).ToArray();
                var journeys=b.PostedFlows.Select(id=>d.FlowPools[id])
                    .Where(p=>p.Kind=="migration" && p.Origin==group.Key)
                    .OrderBy(p=>LocalDepartureSamplingIdentity(d,p),StringComparer.Ordinal).ToArray();
                long left=journeys.Sum(p=>OrdinaryOn(b,p.Id));
                if(left>survived)throw new InvalidOperationException("Excess adult withdrawals");
                void Post(Account w,string status,string trip="",long packed=0) =>
                    RecordCustody(d,b,w,group.Key,status,survived,left,dead,trip,packed);
                // A newly enrolled student left the unclassified cell. Until
                // linked to a specific student record, preserve property in trust.
                foreach(var w in SampleHolders(old,checked(survived+dead+enrolled),enrolled,
                    options.Seed,group.Key,b.Month,"training"))
                {
                    old.Remove(w);
                    Post(w,"unresolved");
                }
                foreach(var w in SampleHolders(old,checked(survived+dead),dead,
                    options.Seed,group.Key,b.Month,"mortality"))
                {
                    old.Remove(w);
                    Post(w,"estate");
                }
                foreach(var w in fresh)
                {
                    if(old.Count<survived)old.Add(w);
                    else Post(w,"unresolved");
                }
                var travelling=SampleHolders(old,survived,left,options.Seed,group.Key,b.Month,"departure").ToList();
                long remaining=left;
                foreach(var p in journeys)
                {
                    long n=OrdinaryOn(b,p.Id);
                    if(n==0)continue;
                    foreach(var w in SampleHolders(travelling,remaining,n,options.Seed,group.Key,b.Month,
                        "route/"+LocalDepartureSamplingIdentity(d,p)))
                    {
                        travelling.Remove(w);
                        old.Remove(w);
                        Post(w,"transit",p.Id,PackPrivateGrain(w,p,room));
                        string from=w.S("custody_ticket");
                        var arrived=d.FlowPools[from];
                        var membership=d.Batches[arrived.SettledMonth].Facts[ArrivalGroup].Single(f=>f.S("ticket")==from);
                        var fact=new Fact {Topic=ResidentArrivalPresence.DirectedDepartureTopic,Subject=membership.Basis,
                            Basis=Key("adult-departure",w.Id,p.Id),
                            Text={["ticket"]=from,["outbound_flow"]=p.Id,["region"]=group.Key},
                            Numbers={["month"]=b.Month,["day"]=b.CutoffExclusive,["people"]=1},
                            Refs={from,p.Id,w.S("custody_receipt")} };
                        if(!b.Facts.TryGetValue(fact.Topic,out var list))b.Facts.Add(fact.Topic,list=new List<Fact>());
                        var same=list.SingleOrDefault(f=>f.Subject==fact.Subject && f.S("outbound_flow")==p.Id);
                        if(same==null)list.Add(fact);
                        else
                        {
                            same.Numbers["people"]++;
                            same.Refs.Add(w.S("custody_receipt"));
                        }
                    }
                    remaining-=n;
                }
                if(remaining!=0 || travelling.Count!=0 || old.Count>survived-left)
                    throw new InvalidOperationException("Beneficiary destinations disagree with the census");
                foreach(var w in old)Post(w,"resident");
            }
            // Arrivals follow this period's departures. No ticket is admitted
            // on the strength of a promise, and no arrival can leave twice.
            foreach(var w in oldTransit)
            {
                var p=d.FlowPools[w.S("custody_journey")];
                if(!b.SettledFlows.Contains(p.Id))continue;
                if(p.Status!="settled" || p.SettledMonth!=b.Month || p.Origin!=TrialSite(w) ||
                    OrdinaryOn(d.Batches[p.StartMonth],p.Id)<=0)
                    throw new InvalidOperationException("Beneficiary lacks a settled journey");
                if(w.S("grain_site")==p.Id)w.Text["grain_site"]=p.Destination;
                w.Text["custody_ticket"]=p.Id;
                RecordCustody(d,b,w,p.Destination,"resident",0,0,0,p.Id);
            }
        }
    }
}
