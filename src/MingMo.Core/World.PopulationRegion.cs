using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Nature;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // Developer audit, never a participant observation. The support is the
        // resident population on entry to this monthly settlement. Work and
        // pressure classify that group. In V5 this includes completed day
        // events and physical arrivals before the final transfers.
        public PopulationFrame ReadRegionPopulation(string region,int month)
        {
            if(string.IsNullOrWhiteSpace(region) || !opening.Regions.ContainsKey(region))
                throw new ArgumentException("Unknown resident region",nameof(region));
            if(month<1 || !state.Batches.TryGetValue(month,out var batch))
                throw new ArgumentOutOfRangeException(nameof(month),"A completed monthly cutoff is required");
            int day=batch.CutoffExclusive;
            long people=batch.OpeningBalances[region].People;
            var vital = Regional("resident_exposure_settled");
            if (vital != null)
                people = checked(people + vital.N("month_births") - vital.N("month_deaths") +
                    vital.N("month_incoming") - vital.N("month_outgoing"));
            string key=Key("population",batch.Id,region,vital == null ? "opening" : "pre_transfer");
            var rows=new List<PopulationCell>();
            void Partition(PopulationAxis axis,string basis,params (string label,long count)[] parts)
            {
                long remainder=people;
                foreach(var part in parts)
                {
                    if(part.count<0 || part.count>remainder)
                        throw new InvalidOperationException("Population evidence exceeds its support: "+basis);
                    rows.Add(new PopulationCell(axis,part.label,part.count,part.count,basis+"/"+part.label,day));
                    remainder-=part.count;
                }
                rows.Add(new PopulationCell(axis,PopulationFrame.Unknown,remainder,remainder,basis+"/unclassified",day));
            }
            Fact Regional(string topic)
            {
                if(!batch.Facts.TryGetValue("environment",out var facts))return null;
                return facts.SingleOrDefault(f=>f.Topic==topic && f.Subject==region &&
                    f.N("day")==day && f.N("month")==month);
            }
            void Bounded(PopulationAxis axis, string basis, string label, long count)
            {
                long lower = Math.Max(0, count - vital.N("month_deaths") - vital.N("month_outgoing"));
                long upper = Math.Min(people, count);
                rows.Add(new PopulationCell(axis, label, lower, upper, basis + "/" + label, day));
                if (axis == PopulationAxis.Residence)
                {
                    rows.Add(new PopulationCell(axis, "other_resident", people - upper, people - lower,
                        basis + "/other_resident", day));
                    rows.Add(new PopulationCell(axis, PopulationFrame.Unknown, 0, 0, basis + "/unclassified", day));
                }
                else rows.Add(new PopulationCell(axis, PopulationFrame.Unknown, people - upper, people - lower,
                    basis + "/unclassified", day));
            }
            var pressure=Regional("group_pressure");
            var social=Regional("region_social_settled");
            if((pressure!=null && pressure.N("actual_people",-1)!=people) ||
               (social!=null && social.N("people",-1)!=people))
                throw new InvalidOperationException("Monthly support differs from the population ledger");
            var previous=month==1?null:state.Batches[month-1];
            string prior=previous?.Id??"opening";
            var arrivals=new List<FlowPool>();
            var departures=new List<FlowPool>();
            var firsthand=new List<string>();
            long witnessed=0;
            if(previous!=null)
            {
                foreach(string id in previous.SettledFlows)
                {
                    var ticket=state.FlowPools[id];
                    if(ticket.Kind!="migration" || ticket.Destination!=region)continue;
                    if(ticket.Status!="settled" || ticket.SettledMonth!=previous.Month)
                        throw new InvalidOperationException("Unsettled arrival in prior census");
                    if (vital != null && CommittedGroupLife.ArrivalDay(previous, ticket) < previous.CutoffExclusive)
                        continue;
                    arrivals.Add(ticket);
                    string owner=ArrivalAddress(id);
                    string noteId=ArrivalMailId(previous.Month,owner,owner,PersonalArrival,id);
                    if(!state.SignalPools.TryGetValue(noteId,out var note) || note.Status!="received" ||
                        note.Topic!=PersonalArrival || note.BatchId!=previous.Id ||
                        note.Source!=owner || note.Recipient!=owner || note.ReceivedMonth!=previous.Month ||
                        note.Values.N("day")!=previous.CutoffExclusive || note.Values.S("ticket")!=id ||
                        note.Values.S("region")!=region || !note.Values.Refs.Contains(id))continue;
                    firsthand.Add(noteId);
                    witnessed=checked(witnessed+ticket.People);
                }
                foreach(string id in previous.PostedFlows)
                {
                    var ticket=state.FlowPools[id];
                    if(ticket.Kind=="migration" && ticket.Origin==region)departures.Add(ticket);
                }
            }
            long recent=checked(arrivals.Sum(t=>t.People) + (vital?.N("month_incoming") ?? 0));
            if(pressure!=null && pressure.N("actual_migration_in",-1)!=recent)
                throw new InvalidOperationException("Resident intake differs from physical arrivals");
            string migration = key+"/"+prior+"/settled_migration";
            string knowledge = key+"/"+prior+"/"+PersonalArrival+"/"+string.Join(";",firsthand);
            if (vital == null)
            {
                Partition(PopulationAxis.Residence,migration,("recent_arrival",recent),("other_resident",people-recent));
                Partition(PopulationAxis.Knowledge,knowledge,("firsthand_arrival",witnessed));
            }
            else
            {
                Bounded(PopulationAxis.Residence, migration, "recent_arrival", recent);
                Bounded(PopulationAxis.Knowledge, knowledge, "firsthand_arrival", witnessed);
            }

            string socialKey=key+"/environment/region_social_settled";
            if(social==null)
            {
                Partition(PopulationAxis.Household,socialKey);
                Partition(PopulationAxis.Livelihood,socialKey);
            }
            else
            {
                long adults=social.N("working_age"), unpaired=social.N("unpaired_adults");
                // Other adults have no inferred spouse, family link or household title.
                Partition(PopulationAxis.Household,socialKey,("dependent",social.N("dependents")),
                    ("unpaired_adult",unpaired),("other_adult",adults-unpaired));
                // These are disjoint allocations of Society's monthly worker
                // pool. Industry counts are downstream uses, never added again.
                Partition(PopulationAxis.Livelihood,socialKey,
                    new[]{"productive_workers","care_workers","students","teachers",
                        "qualified_service_workers","service_workers","public_labor_used","household_formation_workers"}
                        .Select(label=>(label,social.N(label))).ToArray());
            }
            string pressureKey=key+"/environment/group_pressure";
            if(pressure==null)Partition(PopulationAxis.Wellbeing,pressureKey);
            else Partition(PopulationAxis.Wellbeing,pressureKey,
                new[]{"infirm","strained","recovering","stable_people"}.Select(label=>(label,pressure.N(label))).ToArray());

            // This month's new credentials were still pending at opening.
            string skills=key+"/"+prior+"/resident_groups_net_migration";
            if(vital!=null && social!=null)
                Partition(PopulationAxis.Affiliation, socialKey, ("qualified", social.N("qualified")));
            else if(previous!=null && previous.Regions[region].ResidentGroups.Count>0)
            {
                long Qualified(SortedDictionary<string,long> groups) => groups
                    .Where(p=>p.Key=="qualified" || p.Key=="clerical" || p.Key=="other_qualified").Sum(p=>p.Value);
                long qualified=checked(Qualified(previous.Regions[region].ResidentGroups)-
                    departures.Sum(t=>Qualified(t.PeopleGroups))+arrivals.Sum(t=>Qualified(t.PeopleGroups)));
                Partition(PopulationAxis.Affiliation,skills,("qualified",qualified));
            }
            else if(month==1 && social!=null)
                Partition(PopulationAxis.Affiliation,socialKey+"/qualified_less_new",("qualified",
                    social.N("qualified")-social.N("new_qualifications")));
            else Partition(PopulationAxis.Affiliation,skills);

            // Only private balances whose prior custody attests a distinct
            // resident. Do not distribute public stock, infer poverty or count
            // this month's new payee as an opening owner.
            var owners=new HashSet<string>(StringComparer.Ordinal);
            var sources=new List<string>();
            if(previous!=null && previous.Facts.TryGetValue("settlement",out var receipts))
                foreach(var receipt in receipts.Where(r=>r.Topic==CustodyTopic && r.Subject==region &&
                    r.S("outcome")=="resident" && r.N("day")==previous.CutoffExclusive))
                {
                    if(!batch.OpeningBalances.TryGetValue(receipt.S("recipient"),out var wallet) ||
                       !IsBeneficiary(wallet) || wallet.N("beneficiary_count")!=1 ||
                       wallet.S("custody_receipt")!=receipt.Basis || wallet.S("custody_status")!="resident" ||
                       TrialSite(wallet)!=region || wallet.S("custody_key")!=receipt.S("anchor") ||
                       receipt.S("anchor")=="" || (wallet.Grain<=0 && wallet.Silver<=0))continue;
                    if(owners.Add(receipt.S("anchor")))sources.Add(receipt.Basis);
                }
            string property = key+"/opening_balances/"+CustodyTopic+"/"+string.Join(";",sources);
            if(vital == null) Partition(PopulationAxis.Property,property,("employment_holding",owners.Count));
            else Bounded(PopulationAxis.Property,property,"employment_holding",owners.Count);
            return new PopulationFrame(key,day,people,rows);
        }
    }
}
