using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string Member="member/", OpeningMember="v5/member/", WorkOffer="work_offer/",
            WorkShift="work_shift/", Judgment="judgment/";
        // Identifiers are sparse individual seats in the closed census. A
        // profile grants no people, pay, stock, appointment or work permit.
        private void CheckMemberProfiles()
        {
            if(options.Parameters.TryGetValue("v5/autonomy",out var mode) &&
               (atlas==null || mode==null || mode.Numbers.Count!=1 || mode.Text.Count!=0 ||
                mode.Refs.Count!=0 || mode.N("enabled",-1)<0 || mode.N("enabled")>1))
                throw new ArgumentException("Invalid v5/autonomy control");
            foreach(var p in options.Parameters.Where(p=>p.Key.StartsWith(OpeningMember,StringComparison.Ordinal)))
            {
                var parts=p.Key.Substring(OpeningMember.Length).Split('/');
                var r=p.Value;
                if(atlas==null || parts.Length!=3 || !opening.Regions.TryGetValue(parts[0],out var region) ||
                   !(parts[1]=="household" || parts[1]=="steward" || parts[1]=="clerk" || parts[1]=="cultivator" ||
                     parts[1]=="keeper" || parts[1]=="factor" || parts[1]=="weaver") ||
                   !long.TryParse(parts[2],out long slot) || slot<1 || slot>region.People || Number(slot)!=parts[2] ||
                   r==null || r.Refs.Count!=0 || r.Text.Count!=1 || string.IsNullOrWhiteSpace(r.S("id")) ||
                   r.S("id").Length>64 || r.S("id").Contains("/") ||
                   r.Numbers.Any(n=>!new[]{"risk","care","skill","wage_floor","duty"}.Contains(n.Key) ||
                       n.Value<0 || n.Value>1000))
                    throw new ArgumentException("Invalid individual profile "+p.Key);
            }
            if(options.Parameters.Where(p=>p.Key.StartsWith(OpeningMember,StringComparison.Ordinal))
                .GroupBy(p=>p.Value.S("id"),StringComparer.Ordinal).Any(g=>g.Count()>1))
                throw new ArgumentException("A resident cannot occupy two seats");
            CheckHearthProfiles();
        }

        // A public decision may use its own incumbent's initial profile
        // and yesterday's local burdens. No claimant's means or intentions.
        private void ProjectDistrictProfiles(MonthInput input)
        {
            var prior=state.Domains[DayFrame];
            foreach(var id in opening.Regions.Keys)
            {
                string key=OpeningMember+Key(id,"clerk","2");
                if(options.Parameters.TryGetValue(key,out var profile))
                    input.Options.Parameters[key]=WorldSave.Copy(profile);
                var source=prior.Rows["local/"+id];
                var local=input.Environment.Row("local/"+id);
                foreach(string field in new[]{"day","house_care_gap","house_care_pool"})
                    local.Numbers[field]=source.N(field);
            }
        }

        private static Record OptionFor(string id,string action,string target,string site,long gain,long cost,
            long risk=0,long hours=0,long duty=0,string permit="")
        {
            return new Record {Text={["id"]=id,["action"]=action,["place"]=site,["target"]=target,["permit"]=permit},
                Numbers={["benefit"]=gain,["cost"]=cost,["risk"]=risk,["hours"]=hours,
                    ["stamina"]=hours,["meets_duty"]=duty}};
        }

        // A seat is expanded on first participation. Its own pay and task
        // receipts stay with the holder. Holding an office is a separate fact.
        private Record Participant(DomainState frame,string home,string role,long index,int day,string tenure="")
        {
            string seat=Key(home,role,Number(index));
            string address=Member+seat+(tenure==""?"":"/"+Uri.EscapeDataString(tenure));
            if(frame.Rows.TryGetValue(address,out var member))return member;
            options.Parameters.TryGetValue(OpeningMember+seat,out var profile);
            // Opening preferences belong to the first holder. A successor
            // cannot inherit the predecessor's identity or work experience.
            if(tenure!="" && WithPrefix(frame,Member+seat+"/").Any())profile=null;
            string name=profile==null?address:"local/"+Uri.EscapeDataString(profile.S("id"));
            member=new Record {Text={["id"]=name,["seat"]=address,["region"]=home,["role"]=role,
                ["tenure"]=tenure,["source"]=profile==null?"resident_cohort":"specified_resident"},
                Numbers={["index"]=index,["first_day"]=day,["training"]=profile?.N("skill")??0,
                    ["risk_basis"]=profile?.N("risk",1)??1,["care_basis"]=profile?.N("care")??0,
                    ["wage_floor"]=Math.Max(1,profile?.N("wage_floor")??1),
                    ["public_duty"]=profile?.N("duty",1)??1}};
            frame.Rows.Add(address,member);
            return member;
        }

        private static Record Outlook(Record person,Record local,int day,long hours)
        {
            var actor=new Record();
            actor.Text["id"]=person.S("id");
            long skill=person.N("training")+person.N("certified_shifts");
            long fatigue=person.N("worked_day")==day-1?person.N("consecutive"):0;
            // The district's queue is not one person's private burden.
            // An individual can surrender at most one shift to that queue.
            long care=Math.Min(1,local.N("house_care_gap"))+person.N("care_basis");
            long disappointed=Math.Max(0,person.N("failed")-person.N("helped"));
            actor.Numbers["hours"]=hours;
            actor.Numbers["stamina"]=Math.Max(0,hours+skill+Math.Max(0,local.N("house_full_limit")-
                local.N("house_work_cap"))-fatigue/7);
            actor.Numbers["care"]=care;
            actor.Numbers["stay_home"]=local.N("house_care_gap")>local.N("house_care_pool")?1:0;
            actor.Numbers["risk"]=person.N("risk_basis")+disappointed;
            actor.Numbers["skill"]=skill;
            return actor;
        }

        private static void Worked(Record member,int day,long paid,long seconds,long helped,bool preparing=false)
        {
            if(member.N("worked_day")==day)throw new InvalidOperationException("A person accepted a second shift");
            member.Numbers["consecutive"]=member.N("worked_day")==day-1?member.N("consecutive")+1:1;
            member.Numbers["worked_day"]=day;
            Add(member,"earned",paid);
            Add(member,"savings",paid);
            if(preparing)
            {
                Add(member,"preparation_seconds",seconds);
                return;
            }
            // Signing on or sitting idle at a cleared landing is not practice.
            Add(member,helped>0?"helped":"failed",1);
            if(helped<=0)return;
            Add(member,"served",helped);
            Add(member,"completed_seconds",seconds);
            member.Numbers["certified_shifts"]=member.N("completed_seconds")/WorkLength;
        }

        private static long LandingBid(Record member,Record local,long hands,long outstanding)
        {
            long missed=local.N("window_gap");
            // A scarce shift, unmet meals and foregone paid work have a
            // reserve price. No district or calendar owns a special tariff.
            long competition=(outstanding-1)/Math.Max(1,hands);
            long alternative=local.N("house_paid_present")>0 && local.N("prod_farm")>=hands?1:0;
            return checked(member.N("wage_floor")+competition+alternative+
                (missed>0 && member.N("savings")==0?1:0));
        }

        private static void CarryMembers(DomainState old,DomainState plan)
        {
            foreach(var p in WithPrefix(old,Member))plan.Rows.Add(p.Key,EnvironmentRules.CloneRecord(p.Value));
        }

        private static long FreePrivateCash(WorldState at,string home)=>
            Math.Max(0,UntaggedCapital(at.Accounts[home])-DueCash(at,home,at.Month+1));
    }
}
