using System;
using System.IO;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private void ScheduleTenderDay(int day,DomainState plan,Action<int,int,string,Action> at)
        {
            if (!tenderEnabled) return;
            foreach (var p in WithPrefix(plan,TenderTerms.Lot))
            {
                var r=p.Value;
                if (r.N("workers")>0)
                    at(WorkClose,4,"assay/"+p.Key,()=>
                    {
                        if (IndustryLost(r.S("owner"),day,WorkClose)!=r.N("stopped_today"))
                            throw new InvalidOperationException("Assay worked through a closure");
                    });
                if (r.N("paid_day")!=day) continue;
                at(WorkClose,5,"pay/"+p.Key,()=>
                {
                    var owner=state.Accounts[r.S("owner")];
                    var dealer=state.Accounts[r.S("merchant")];
                    long pay=r.N("paid_silver");
                    if (owner.N(p.Key)!=r.N("units") || dealer.N(p.Key)!=0 || pay<=0 ||
                        pay>DealerCash(state,dealer.Id) || owner.Location!=dealer.Location ||
                        r.N("assay_day")>=day || pay+r.N("fee_retained")!=r.N("gross"))
                        throw new InvalidOperationException("Tender cannot be settled");
                    // The dealer pays net of its fee. A held fraction is
                    // never credited as new silver to either party.
                    owner.Numbers.Remove(p.Key);
                    dealer.Numbers.Add(p.Key,r.N("units"));
                    dealer.Silver-=pay;
                    owner.Silver=checked(owner.Silver+pay);
                });
            }
        }

        private void TenderCustody(Record total)
        {
            if (!tenderEnabled) return;
            foreach (var p in WithPrefix(state.Domains[DayFrame],TenderTerms.Lot))
            {
                var lot=p.Value;
                string item=lot.S("medium");
                long physical=0;
                foreach (var a in state.Accounts.Values.Where(a=>a.N(p.Key)>0))
                {
                    long units=a.N(p.Key);
                    Add(total,"tender_"+item+(PortMerchant(a.Id)?"_merchant":"_resident"),units);
                    physical=checked(physical+units);
                }
                if (physical!=lot.N("units")) throw new InvalidOperationException("Tender custody diverged");
                Add(total,"tender_"+item,physical);
                Add(total,"tender_face",lot.N("face"));
                if (item=="bullion") Add(total,"tender_fine_milli",checked(physical*lot.N("fineness")));
            }
        }

        private void ReadTenderTime(DomainState view)
        {
            if (!tenderEnabled) return;
            foreach (var p in WithPrefix(LatestClose.Domains[DayFrame],"tender/"))
            {
                var row=view.Rows[p.Key]=EnvironmentRules.CloneRecord(p.Value);
                if (OpenDayPhase==0) continue;
                var planned=reservedDay.Rows[p.Key];
                if (!p.Key.StartsWith(TenderTerms.Lot,StringComparison.Ordinal))
                {
                    if (planned.N("posted_day")==OpenDayPhase)
                    {
                        row.Text["state"]="local_handover";
                        row.Numbers["elapsed"]=secondInDay;
                        row.Numbers["remaining"]=SecondsPerDay-secondInDay;
                    }
                    continue;
                }
                if (secondInDay<Morning) continue;
                if (secondInDay>=WorkClose && (planned.N("workers")>0 || planned.N("paid_day")==OpenDayPhase))
                    row=view.Rows[p.Key]=EnvironmentRules.CloneRecord(planned);
                row.Numbers["workers"]=planned.N("workers");
                long stopped=planned.N("workers")*IndustryLost(row.S("owner"),OpenDayPhase,secondInDay);
                long elapsed=Math.Min(WorkLength-p.Value.N("worked"),
                    planned.N("workers")*ProductiveSeconds(secondInDay)-stopped);
                row.Numbers["stopped_today"]=stopped;
                row.Numbers["worked_today"]=elapsed;
                row.Numbers["worked"]=p.Value.N("worked")+elapsed;
                row.Numbers["remaining"]=WorkLength-row.N("worked");
                if (planned.N("workers")>0 && secondInDay<WorkClose)
                    row.Text["session"]=row.N("remaining")==0 ? "await_close" : secondInDay>=Noon && secondInDay<Afternoon ? "recess" :
                        exposure.Stopped(row.S("owner"),ElapsedSeconds,true) ? "stopped" : "assay";
            }
        }

        private void ValidateTender(DomainState frame)
        {
            if (!tenderEnabled) return;
            foreach (var p in options.Parameters.Where(k=>k.Key.StartsWith(TenderTerms.Input,StringComparison.Ordinal)))
            {
                string key=p.Key.Substring(3);
                if (!frame.Rows.TryGetValue(key,out var r) || p.Value.Text.Any(q=>r.S(q.Key)!=q.Value) ||
                    p.Value.Numbers.Any(q=>r.N(q.Key)!=q.Value) || !r.Refs.Contains(p.Key))
                    throw new InvalidDataException("Missing tender authority");
                if (!key.StartsWith(TenderTerms.Lot,StringComparison.Ordinal)) continue;
                string owner=r.S("owner");
                long paid=r.N("paid_day"),assay=r.N("assay_day"),worked=r.N("worked");
                if (state.Accounts[r.S("holder")].N(key)!=r.N("units") ||
                    state.Accounts.Values.Sum(a=>a.N(key))!=r.N("units") ||
                    r.S("holder")!=(paid==0?owner:r.S("merchant")) || worked<0 || worked>WorkLength ||
                    (worked==WorkLength)!=(assay>0) || assay>state.Day ||
                    assay>0 && (assay<=r.N("presented_day") || r.N("measured_units")!=r.N("units")) ||
                    (paid!=0)!=(r.S("state")=="exchanged") ||
                    paid>0 && (paid<=assay || paid>state.Day || r.N("paid_at")!=CloseAt(paid-1)+WorkClose ||
                        r.N("net")!=r.N("paid_silver") || r.N("paid_silver")<r.N("minimum") ||
                        r.N("gross")!=r.N("paid_silver")+r.N("fee_retained")))
                    throw new InvalidDataException("Invalid exchange receipt");
                if (r.N("presented_day")>0)
                {
                    var tariff=frame.Rows[TenderTerms.Counter+owner];
                    if (r.S("merchant")!=tariff.S("merchant") || r.S("medium")!=tariff.S("medium") ||
                        tariff.N("posted_day")<tariff.N("from") || r.N("presented_day")<tariff.N("readable_day") ||
                        r.N("presented_at")!=CloseAt(r.N("presented_day")) ||
                        !frame.Rows.TryGetValue(r.S("claim"),out var debt) || debt.S("from")!=owner ||
                        r.N("short_at_request")<=0 || r.N("short_at_request")>debt.N("silver") ||
                        assay>0 && (assay>tariff.N("until") || r.N("assayed_at")!=CloseAt(assay-1)+WorkClose) ||
                        paid>0 && (assay==0 || paid>tariff.N("until") || r.N("fee_retained")!=tariff.N("fee") ||
                            r.N("paid_silver")>r.N("available_at_payment")))
                        throw new InvalidDataException("Unlicensed or expired tender");
                }
                var local=frame.Rows["local/"+owner];
                HouseholdShifts.Left(local);
                if (r.N("workers")>local.N("tender_workers"))
                    throw new InvalidDataException("Double-booked tender worker");
            }
        }
    }
}
