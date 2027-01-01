using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MingMo.Core.Spatial;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // Partition the actual opening-balance checks in Clear. Claims still
        // compete globally in their original order and draw on individual
        // holders. No district can spend a neighbour's stock.
        private IEnumerable<KeyValuePair<string,Account>> ClearingAccounts(
            SortedDictionary<string,Account> free, Batch batch)
        {
            if (!UsesWorldDay) return free;
            var members=DistrictPlan(batch.Month-1);
            var entries=new List<Fact>();
            batch.Facts.Add("districts",entries);
            var sequence=new List<KeyValuePair<string,Account>>(free.Count);
            string version=DistrictVersion(members.Values,"next_group");
            foreach (var group in free.GroupBy(p=>members.TryGetValue(p.Value.Location,out var m)
                     ? m.S("next_group") : "unassigned", StringComparer.Ordinal))
            {
                var receipt=new Fact {Topic="district_clearance", Subject=group.Key, Basis=version};
                foreach (var pair in group)
                {
                    if (members.ContainsKey(pair.Key) && members[pair.Key].S("next_group")!=group.Key)
                        throw new InvalidOperationException("Resident account lost its clearing district");
                    receipt.Refs.Add(pair.Key);
                    sequence.Add(pair);
                }
                entries.Add(receipt);
            }
            if (sequence.Count!=free.Count || members.Keys.Any(id=>!free.ContainsKey(id)))
                throw new InvalidOperationException("Incomplete settlement work list");
            return sequence;
        }

        // Consult the same holder reservations before and after fair filling.
        // Physical units are reconciled separately and never pooled as cash.
        private void DistrictLimits(Batch batch,SortedDictionary<string,Account> free,bool after)
        {
            if (!UsesWorldDay) return;
            foreach (var f in batch.Facts["districts"])
            {
                void Budget(string name,Func<Account,long> read)
                {
                    long value=f.Refs.Sum(key=>read(free[key]));
                    if (!after) f.Numbers["available_"+name]=value;
                    else
                    {
                        long used=checked(f.N("available_"+name)-value);
                        if (used<0 || value<0) throw new InvalidOperationException("Invalid district allocation "+name);
                        f.Numbers["reserved_"+name]=used;
                    }
                }
                Budget("people",a=>a.People);
                Budget("grain",a=>a.Grain);
                Budget("silver",a=>a.Silver);
                Budget("fiber",a=>a.Fiber);
            }
        }

        private List<Fact> DistrictDecisions(MonthInput market)
        {
            var plan=DistrictPlan(market.Month-1);
            string version=DistrictVersion(plan.Values,"next_group");
            string digest=WorldSave.Digest(market);
            var facts=new List<Fact>();
            foreach(var p in market.Accounts)
            {
                var holder=p.Value;
                facts.Add(new Fact { Topic="district_decision", Subject=p.Key, Basis=version,
                    Text={ ["account_sha256"]=WorldSave.Digest(holder),["market_sha256"]=digest,
                        ["group"]=plan.TryGetValue(holder.Location,out var m) ? m.S("next_group") : "unassigned" },
                    Numbers={ ["people"]=holder.People,["grain"]=holder.Grain,["silver"]=holder.Silver,
                        ["need"]=holder.Need,["working_capital"]=holder.WorkingCapital } });
            }
            return facts;
        }

        private static readonly string[] DistrictUnits =
            { "people","grain","silver","fiber","timber","iron_tools","escrow_silver","private_grain" };

        private void CloseDistricts(Batch batch)
        {
            var entries=batch.Facts["districts"];
            var prior=DistrictPlan(batch.Month-1);
            var members=DistrictReview(batch,prior);
            string version=members.Values.First().Basis;
            if (entries.Any(f=>f.Basis!=version))
                throw new InvalidOperationException("Clearing district changed inside the period");
            var sites=Atlas.Reference.Sites.ToLookup(p=>p.Value.S("group"),StringComparer.Ordinal);
            foreach (var member in members.Values)
            {
                string id=member.Subject;
                member.Text["applied_reason"]=prior[id].S("next_reason");
                foreach(var site in sites[id]) member.Refs.Add("site/"+site.Key);
                member.Numbers["closed_people"]=state.Accounts[id].People;
                member.Numbers["closed_grain"]=state.Accounts[id].Grain;
                member.Numbers["closed_silver"]=state.Accounts[id].Silver;
                entries.Add(member);
            }
            var settlements=new Dictionary<string,Fact>(StringComparer.Ordinal);
            foreach (var member in members.Values)
            {
                string group=member.S("group");
                if (!settlements.TryGetValue(group,out var total))
                {
                    total=new Fact { Topic="district_close",Subject=group,Basis=version };
                    settlements.Add(group,total);
                    entries.Add(total);
                }
                total.Refs.Add(member.Subject);
                foreach (string key in new[]{"closed_people","closed_grain","closed_silver"})
                    total.Numbers[key]=checked(total.N(key)+member.N(key));
            }
            // A pool can be posted and received on different cuts. Its ticket
            // ID survives every remap. Dispatch and intake never settle it again.
            void Reconcile(IEnumerable<string> ids,string phase)
            {
                var seen=new HashSet<string>(StringComparer.Ordinal);
                foreach (string id in ids)
                {
                    if (!seen.Add(id)) throw new InvalidOperationException("Duplicate district posting "+id);
                    var flow=state.FlowPools[id];
                    string Group(string account) => members.TryGetValue(DistrictLocation(account),out var member)
                        ? member.S("group") : "unassigned";
                    string from=Group(flow.Origin), to=Group(flow.Destination);
                    var journey=state.Domains[DayFrame].Rows[FreightLine+id];
                    bool intake=phase=="district_intake";
                    bool kit=RepairDelivery(flow.Kind);
                    bool sale=IsTrade(flow.Kind) || flow.Kind=="repair_purchase";
                    long sent=journey.N("sent_day"), arrived=journey.N("arrived_day");
                    long eventDay=intake ? arrived : sent;
                    if (eventDay<=batch.CutoffExclusive-30 || eventDay>batch.CutoffExclusive ||
                        journey.Refs[0]!=id || intake && flow.Status!="settled")
                        throw new InvalidOperationException("Wrong cut for district ticket "+id);
                    // A sale holds the buyer's money. Only the separate reverse
                    // payment moves silver. A traveller consumes provisions
                    // between dispatch and intake. Private packs never become
                    // part of the destination's spendable general stores.
                    var transfer=new Fact { Topic=phase,Subject=id,Basis=version,
                        Text={ ["origin"]=flow.Origin,["destination"]=flow.Destination,["basis"]=flow.Basis,
                               ["from"]=from,["to"]=to,["kind"]=flow.Kind,["batch"]=flow.BatchId,
                               ["grain_custody"]=IsReliefShipment(flow) ? "food_relief" :
                                   flow.Kind=="migration" ? "passage" : "ordinary",
                               ["silver_custody"]=sale ? "buyer_escrow" : IsGrant(flow) ? "food_relief" : "transfer" },
                        Numbers={ ["people"]=flow.People,["grain"]=flow.Grain,["silver"]=flow.Silver,
                                  ["transported_silver"]=sale ? 0 : flow.Silver,
                                  ["escrow_silver"]=sale ? flow.Silver : 0,
                                  ["sent_day"]=sent,["posted_second"]=CloseAt(eventDay),
                                  ["timber"]=kit ? 1 : 0,["iron_tools"]=kit ? 1 : 0,
                                  ["fiber"]=flow.Fiber }, Refs=flow.Route.ToList() };
                    if (intake)
                    {
                        transfer.Numbers["arrived_day"]=arrived;
                        transfer.Numbers["arrived_at"]=journey.N("arrived_at");
                    }
                    if (flow.Kind=="migration")
                    {
                        transfer.Numbers["packed_grain"]=journey.N("passage_packed");
                        transfer.Numbers["private_grain"]=journey.N(intake ? "passage_private_stock" : "passage_private_packed");
                    }
                    entries.Add(transfer);
                    if (from==to || from=="unassigned" || to=="unassigned") continue;
                    foreach (string unit in DistrictUnits)
                    {
                        string debit=phase+"_out_"+unit, credit=phase+"_in_"+unit;
                        long quantity=transfer.N(unit=="silver" ? "transported_silver" : unit);
                        var a=settlements[from];
                        var b=settlements[to];
                        a.Numbers[debit]=checked(a.N(debit)+quantity);
                        b.Numbers[credit]=checked(b.N(credit)+quantity);
                    }
                }
                foreach (string unit in DistrictUnits)
                    if (settlements.Values.Sum(r=>r.N(phase+"_out_"+unit))!=settlements.Values.Sum(r=>r.N(phase+"_in_"+unit)))
                        throw new InvalidOperationException("Unbalanced district tickets");
            }
            Reconcile(batch.PostedFlows,"district_dispatch");
            Reconcile(batch.SettledFlows,"district_intake");
        }

        /// <summary>Active clearing groups for the next posting. A completed
        /// period's immutable version is recorded on its own Batch.Facts.</summary>
        public DomainState ReadDistricts()
        {
            RequireWorldClock();
            var view=new DomainState();
            var plan=DistrictPlan(state.Month);
            var header=view.Row("districts");
            header.Text["rule"]=DistrictRule;
            header.Text["version"]=DistrictVersion(plan.Values,"next_group");
            header.Text["access"]="observer_only";
            header.Numbers["closed_day"]=Day;
            header.Numbers["effective_from_day"]=checked((long)state.Month*30+1);
            header.Numbers["enabled"]=ReviewEnabled ? 1 : 0;
            var sites=Atlas.Reference.Sites.ToLookup(p=>p.Value.S("group"), StringComparer.Ordinal);
            foreach (var p in plan)
            {
                string id=p.Key, group=p.Value.S("next_group");
                var row=EnvironmentRules.CloneRecord(p.Value);
                view.Rows.Add("region/"+id,row);
                row.Text["group"]=group;
                row.Text["previous_group"]=p.Value.S("group");
                row.Text["label"]=opening.Regions[id].Label;
                row.Text["access_site"]=Atlas.Reference.Hubs.TryGetValue(id,out var hub)?hub:"";
                if(row.Refs.Count==0) foreach (var site in sites[id]) row.Refs.Add("site/"+site.Key);
                var total=view.Row(group);
                total.Refs.Add("region/"+id);
                var account=LatestClose.Accounts[id];
                total.Numbers["people"]=checked(total.N("people")+account.People);
                total.Numbers["grain"]=checked(total.N("grain")+account.Grain);
                total.Numbers["silver"]=checked(total.N("silver")+account.Silver);
            }
            header.Numbers["groups"]=plan.Values.Select(f=>f.S("next_group")).Distinct().Count();
            return view;
        }

        public DomainState ReadDistrictCustody()
        {
            var view=ReadDistricts();
            var groups=opening.Regions.Keys.ToDictionary(id=>id,id=>view.Rows["region/"+id].S("group"),StringComparer.Ordinal);
            SettlementCustody.Project(view,state,opening,groups,ReadWorldTime());
            return view;
        }

        public DomainState ReadDistrictClose(int month)
        {
            RequireWorldClock();
            if (!state.Batches.TryGetValue(month,out var batch) ||
                !batch.Facts.TryGetValue("districts",out var facts))
                throw new ArgumentException("No district close was committed for this month.");
            var view=new DomainState();
            var header=view.Row("districts");
            header.Text["access"]="observer_only";
            header.Text["next_version"]=facts.First(f=>f.Topic=="district_member").S("next_version");
            header.Text["batch"]=batch.Id;
            header.Text["version"]=facts.First().Basis;
            header.Text["rule"]=DistrictRule;
            header.Numbers["day"]=batch.CutoffExclusive;
            foreach (var f in facts)
            {
                var row=EnvironmentRules.CloneRecord(f);
                row.Text["version"]=f.Basis;
                view.Rows.Add(f.Topic+"/"+f.Subject,row);
            }
            return view;
        }
    }
}
