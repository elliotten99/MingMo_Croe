using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string Compact = "compact/", OfferLetter = "diplomatic_offer";
        private const string ReplyLetter = "diplomatic_reply", ConfirmLetter = "diplomatic_confirmation";

        private bool DailyCompacts => rules["polities"].Plan == Polities.Plan &&
            opening.Metadata.S("strategic_scope") == "macro-regions/1" &&
            (!options.Parameters.TryGetValue("diplomacy",out var p) || p.N("negotiation_enabled",1) != 0);

        private bool LocalSeat(WorldState w,string actor,out Jurisdiction seat)
        {
            string id = opening.Polities[actor].Seat;
            seat = w.Jurisdictions[id];
            return seat.Controller == actor && w.Domains["polities"].Rows["cabinet/"+actor].N("active") == 1;
        }

        // The seal is evidence about the issuing seat only. Neither the
        // proposal nor an answering office can inspect a remote register.
        private static void StampSeat(Record row,string side,Jurisdiction seat)
        {
            row.Text[side+"_seat"] = seat.Region;
            row.Text[side+"_collector"] = seat.Collector;
            row.Numbers[side+"_controller_since"] = seat.ControllerSince;
            row.Numbers[side+"_collector_since"] = seat.CollectorSince;
        }

        private bool CurrentSeat(WorldState w,Record row,string side) =>
            LocalSeat(w,row.S(side),out var seat) && seat.Region == row.S(side+"_seat") &&
            seat.Collector == row.S(side+"_collector") && seat.ControllerSince == row.N(side+"_controller_since") &&
            seat.CollectorSince == row.N(side+"_collector_since");

        private static bool CompactReadable(Observation n,int day) =>
            n.Status == "received" && IsPost(n) && PostCurrent(n,day) &&
            n.Values.N("post_received_day") > n.Values.N("post_sent_day") &&
            n.Values.N("post_readable_day") == n.Values.N("post_received_day")+1 &&
            n.Values.N("post_readable_day") <= day;

        // Supply and treasury statements remain private to their recipients.
        // No one observes a remote account or assumes cash from missing mail.
        private bool ConsiderCompact(int day,WorldState w,string actor,string peer,Record row,out bool agree)
        {
            string address = "polity:"+actor;
            int month = BusinessMonthForDay(day);
            var mail = w.Known.Values.Where(o => o.Recipient==address && CompactReadable(o,day));
            var reports = mail.Where(o => o.Topic=="regional_return" && month-o.SourceMonth<=6).ToArray();
            var home = reports.Where(o => o.Values.S("controller")==actor)
                .OrderByDescending(o=>o.SourceMonth).ThenBy(o=>o.Id,StringComparer.Ordinal).FirstOrDefault();
            var funds = mail.FirstOrDefault(o => o.Topic=="treasury_statement" && o.Source=="treasury:"+actor &&
                o.Values.S("polity")==actor && month-o.SourceMonth<=3);
            agree = false;
            if (home==null || funds==null) return false;
            var cabinet = w.Domains["polities"].Rows["cabinet/"+actor];
            long cash = Math.Max(0,funds.Values.N("available_silver"));
            agree = MacroDiplomacy.Accept(reports,opening.Polities[actor],cabinet,cash,peer,month);
            row.Text["report"] = home.Id;
            row.Text["statement"] = funds.Id;
            return true;
        }

        private void PlanCompactDay(int day,WorldState closed,DomainState plan)
        {
            if (!DailyCompacts) return;
            foreach (var p in WithPrefix(closed.Domains[DayFrame],Compact)
                .OrderBy(p=>p.Value.N("until")).ThenBy(p=>p.Key,StringComparer.Ordinal))
            {
                var old = p.Value;
                if (day>old.N("until")+30) continue;
                var row = plan.Rows[p.Key] = EnvironmentRules.CloneRecord(old);
                row.Numbers.Remove("office_day");
                if (day>row.N("until")) { row.Text["stage"]="expired"; continue; }
                string stage = row.S("stage");
                if (stage!="offer" && stage!="reply" && stage!="confirmation") continue;
                var incoming = closed.SignalPools[row.S(stage)];
                if (!CompactReadable(incoming,day)) continue;
                string side = stage=="reply" ? "issuer" : "partner";
                string actor = row.S(side), peer = row.S(side=="issuer" ? "partner" : "issuer");
                if (incoming.Recipient!="polity:"+actor || incoming.Source!="polity:"+peer ||
                    incoming.Values.S("proposal")!=row.S("proposal") || incoming.Values.N("until")*30!=row.N("until"))
                    throw new InvalidOperationException("Inconsistent civil correspondence");
                if (!LocalSeat(closed,actor,out var seat) || row.N(side+"_suspended_day")>0 ||
                    stage!="offer" && !CurrentSeat(closed,row,side))
                { row.Text["stage"]="authority_lapsed"; continue; }
                if (incoming.Values.S("issuing_seat")!=opening.Polities[peer].Seat)
                    throw new InvalidOperationException("Missing issuing seat on civil correspondence");
                string decision = incoming.Values.S("decision");
                if (stage=="offer")
                {
                    if (!ConsiderCompact(day,closed,actor,peer,row,out bool yes))
                    { row.Text["waiting"]="local_reports"; continue; }
                    decision = yes ? "agree" : "decline";
                }
                else if (stage=="reply")
                {
                    if (!closed.Domains["polities"].Rows.TryGetValue("relation/"+actor+"/"+peer,out var relation) ||
                        relation.S("sent_offer")!=row.S("proposal"))
                    { row.Text["stage"]="superseded"; continue; }
                }
                var office = plan.Rows[LevyDesk+seat.Region];
                if (!OfficeShift.Reserve(office,"compact")) { row.Text["waiting"]="no_shift"; continue; }
                if (stage=="offer") StampSeat(row,side,seat);
                row.Text.Remove("waiting");
                row.Text["office"] = seat.Region;
                row.Text["actor"] = actor;
                row.Text["action"] = stage;
                row.Text["decision"] = decision;
                row.Numbers["office_day"] = day;
                row.Numbers[stage+"_read_day"] = day;
                row.Numbers[stage+"_signed_at"] = CloseAt(day-1)+WorkClose;
            }
        }

        private void ReadCompactTime(DomainState view)
        {
            foreach (var p in WithPrefix(LatestClose.Domains[DayFrame],Compact))
            {
                var row = view.Rows[p.Key] = EnvironmentRules.CloneRecord(p.Value);
                if (secondInDay<Morning || !reservedDay.Rows.TryGetValue(p.Key,out var proposal) ||
                    proposal.N("office_day")!=OpenDayPhase) continue;
                long work = ProductiveSeconds(secondInDay);
                row.Text["office"] = proposal.S("office");
                row.Text["actor"] = proposal.S("actor");
                row.Text["work"] = work==WorkLength ? "signed" :
                    secondInDay>=Noon && secondInDay<Afternoon ? "recess" : "review";
                row.Numbers["elapsed"] = work;
                row.Numbers["remaining"] = WorkLength-work;
                if (work==WorkLength) row.Text["decision"]=proposal.S("decision");
            }
        }
    }
}
