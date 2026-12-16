using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MingMo.Core
{
    // Pure civil budget rules for one macro period. All receipts here are
    // monthly totals reported to a particular district or cabinet.
    public static class Polities
    {
        private sealed class Candidate
        {
            public string Region = "";
            public long Need;
            public long Grant;
            public int ReportMonth;
            public bool Incumbent;
            public bool Confirmed;
            public bool Continuing;
            public bool Rejected;
            public int ResponseMonth;
            public bool ObservedShortage;
            public bool Reviewed;
            public bool Recovery;
            public bool CompletedService;
            public bool External;
            public int Mandate;
            public int LastPaidMonth;
            public string PaymentReceipt = "";
            public string SurveyId = "";
            public string ControlReport = "";
            public string RecoveryReport = "";
            public CabinetOpportunities.Interest Interest;
            public int Stake => Mandate + (Interest?.Points ?? 0);
            public string Basis = "";
        }

        private static bool Preferred(string goal, Candidate item)
        {
            switch (goal)
            {
                case "hold_districts": return item.Incumbent;
                case "seek_commissions": return !item.Incumbent;
                case "keep_partners": return item.Confirmed || item.Continuing;
                default: throw new ArgumentException("Unknown civil budget priority.", nameof(goal));
            }
        }

        private static int CompareCandidates(string goal, Candidate left, Candidate right)
        {
            int order = left.Rejected.CompareTo(right.Rejected);
            if (order != 0) return order;
            order = right.Continuing.CompareTo(left.Continuing);
            if (order != 0) return order;
            order = Preferred(goal, right).CompareTo(Preferred(goal, left));
            if (order != 0) return order;
            order=right.CompletedService.CompareTo(left.CompletedService);
            if(order!=0)return order;
            order = right.Reviewed.CompareTo(left.Reviewed);
            if (order != 0) return order;
            order = right.Need.CompareTo(left.Need);
            if (order != 0) return order;
            order = right.ObservedShortage.CompareTo(left.ObservedShortage);
            if (order != 0) return order;
            order=left.LastPaidMonth.CompareTo(right.LastPaidMonth);
            return order != 0 ? order : StringComparer.Ordinal.Compare(left.Region, right.Region);
        }

        private static string SupportedCommissioner(SortedDictionary<string, long> support, string incumbent)
        {
            string winner = incumbent;
            long best = support.TryGetValue(incumbent, out long home) ? home : 0;
            foreach (var candidate in support)
            {
                if (candidate.Value > best)
                {
                    best = candidate.Value;
                    winner = candidate.Key;
                }
            }
            return best >= 2 ? winner : incumbent;
        }

        public static DomainRule Rule() { return new DomainRule("polities", "1", Initial, Plan); }

        private static string Num(long value) { return value.ToString(CultureInfo.InvariantCulture); }
        private static string RegionAddress(string id) { return "region:" + id; }
        private static string PolityAddress(string id) { return "polity:" + id; }
        private static string Treasury(string id) { return "treasury:" + id; }
        private static string ValueKey(string first, string second) { return first + "/" + second; }

        private static IEnumerable<string> Claimants(RegionSpec region)
        {
            return region.Claimants.Concat(new[] { region.LegalPolity, region.Controller })
                         .Distinct(StringComparer.Ordinal).OrderBy(p => p, StringComparer.Ordinal);
        }

        public static DomainState Initial(Opening opening)
        {
            var state = new DomainState();
            foreach (var pair in opening.Polities)
            {
                var p = pair.Value;
                if (!string.IsNullOrEmpty(p.Predecessor) && !opening.Polities.ContainsKey(p.Predecessor))
                    throw new ArgumentException("Unknown predecessor of " + pair.Key);
                foreach (string field in new[] {"reserve","aid_ceiling","partners","home_grant","challenger_grant","persistence"})
                    if (p.N(field) < 0) throw new ArgumentException("Negative civil policy: " + field);
                Preferred(p.S("priority", "seek_commissions"), new Candidate());
                state.Row("cabinet/" + pair.Key).Numbers["active"] = p.Active ? 1 : 0;
            }
            foreach (var pair in opening.Regions)
            {
                string rid = pair.Key;
                var def = pair.Value;
                if (Claimants(def).Any(id => !opening.Polities.ContainsKey(id)))
                    throw new ArgumentException("Unknown claimant in " + rid);
                var district = state.Row("district/" + rid);
                district.Text["legal_polity"] = def.LegalPolity;
                district.Text["collector"] = district.Text["controller"] = def.Controller;
                district.Numbers["since"] = 0;
                var knowledge = state.Row("known/" + ValueKey(def.Controller, rid));
                knowledge.Text["collector"] = def.Controller;
                knowledge.Text["controller"] = def.Controller;
                knowledge.Numbers["source_month"] = 0;
            }
            return state;
        }

        private static DomainState CopyState(DomainState source)
        {
            var state = new DomainState();
            foreach (var pair in source.Rows)
            {
                Record target = state.Row(pair.Key);
                foreach (var entry in pair.Value.Numbers) target.Numbers.Add(entry.Key, entry.Value);
                foreach (var entry in pair.Value.Text) target.Text.Add(entry.Key, entry.Value);
                target.Refs.AddRange(pair.Value.Refs);
            }
            return state;
        }

        private sealed class Reports
        {
            private readonly Dictionary<string,Observation> samples = new Dictionary<string,Observation>(StringComparer.Ordinal);
            private static string Key(string recipient, string topic, string source)
            { return recipient + "|" + topic + "|" + source; }

            public Reports(MonthInput input)
            {
                foreach (var obs in input.Known.Values)
                {
                    if (obs.Topic=="relief_arrived" && obs.Values.S("purpose")=="recovery_service") continue;
                    if (obs.SourceMonth < 0 || obs.SourceMonth >= input.Month ||
                        obs.ReceivedMonth <= obs.SourceMonth || obs.ReceivedMonth > input.Month) continue;
                    string key = Key(obs.Recipient, obs.Topic, obs.Source);
                    if (!samples.TryGetValue(key, out var previous) || previous.SourceMonth < obs.SourceMonth)
                        samples[key] = obs;
                }
            }

            public Observation Read(string recipient, string topic, string source)
            {
                samples.TryGetValue(Key(recipient, topic, source), out var value);
                return value;
            }
        }

        private static Signal SignalFor(string sender, string recipient, string topic)
        { return new Signal { Sender=sender, Recipient=recipient, Topic=topic, Lag=1 }; }

        private static string SupportRow(string region, string polity, int month)
        { return "support/" + ValueKey(region, polity) + "/" + Num(month % 3); }

        private static void PlanDistrict(MonthInput input, Reports known, DomainPlan plan, string rid, RegionSpec region)
        {
            var state = plan.State;
            int month = input.Month;
            var local = state.Row("district/" + rid);
            string former = local.S("collector");
            string address = RegionAddress(rid);
            var scores = new SortedDictionary<string,long>(StringComparer.Ordinal);
            bool changedInput = false;
            foreach (string pid in Claimants(region))
            {
                var sample = known.Read(address, "relief_arrived", Treasury(pid));
                if (sample != null && month-sample.SourceMonth <= 3 &&
                    sample.Values.S("region") == rid && sample.Values.S("polity") == pid)
                {
                    long amount = sample.Values.N("amount", sample.Values.N("silver"));
                    var slot = state.Row(SupportRow(rid, pid, sample.SourceMonth));
                    if (amount > 0 && sample.SourceMonth > slot.N("source_month", -1))
                    {
                        slot.Numbers["source_month"] = sample.SourceMonth;
                        slot.Numbers["silver"] = amount;
                        slot.Refs.Clear();
                        slot.Refs.AddRange(sample.Values.Refs.Distinct(StringComparer.Ordinal).OrderBy(k => k,StringComparer.Ordinal));
                        changedInput = true;
                    }
                }
                long total = 0;
                for (int stamp = Math.Max(0, month-3); stamp < month; stamp++)
                    if (state.Rows.TryGetValue(SupportRow(rid,pid,stamp),out var row) && row.N("source_month",-1)==stamp)
                        total = checked(total + row.N("silver"));
                scores[pid] = total;
            }
            string winner = SupportedCommissioner(scores, former);
            if (changedInput && winner != former && month-local.N("since") >= 2)
            {
                local.Text["collector"] = winner;
                local.Numbers["since"] = month;
                local.Text["basis"] = "local-support/" + rid + "/" + Num(month);
                var fact = new Fact { Topic="aggregate_collector_changed", Subject=rid, Basis=local.S("basis") };
                fact.Text["former"] = former;
                fact.Text["polity"] = winner;
                fact.Numbers["effective_month"] = month;
                local.Refs.Clear();
                foreach (var entry in scores)
                {
                    fact.Numbers["support/" + entry.Key] = entry.Value;
                    for (int stamp = Math.Max(0, month-3); stamp < month; stamp++)
                        if (state.Rows.TryGetValue(SupportRow(rid,entry.Key,stamp), out var row) &&
                            row.N("source_month",-1)==stamp)
                        {
                            fact.Refs.AddRange(row.Refs);
                            if (entry.Key == winner) local.Refs.AddRange(row.Refs);
                        }
                }
                plan.Facts.Add(fact);
            }
            string holder = local.S("collector");
            var report = known.Read(address, "fiscal_capacity", PolityAddress(holder));
            bool contested=MacroPolitics.Resolve(input,plan,rid,local);
            if (!contested && local.S("controller") != holder && report != null && report.Values.S("region")==rid &&
                report.Values.S("polity")==holder && report.Values.N("tax_received") > 0 &&
                report.Values.N("latest_departure_month",report.Values.N("fiscal_month",-1)) >= Math.Max(local.N("since"),Math.Max(local.N("contested_since"),local.N("assumed_month"))) && report.Values.N("fiscal_month") < month)
            {
                var fact = new Fact { Topic="aggregate_administration_changed", Subject=rid, Basis=local.S("basis") };
                fact.Text["former"] = local.S("controller");
                fact.Text["polity"] = holder;
                fact.Numbers["tax_received"] = report.Values.N("tax_received");
                fact.Numbers["fiscal_month"] = report.Values.N("fiscal_month");
                fact.Numbers["received_month"] = report.ReceivedMonth;
                fact.Refs.AddRange(local.Refs);
                fact.Refs.AddRange(report.Values.Refs);
                local.Text["controller"] = holder;
                local.Numbers["assumed_month"] = month;
                plan.Facts.Add(fact);
            }
            plan.Jurisdictions[rid] = new Jurisdiction {Region=rid, LegalPolity=local.S("legal_polity"),
                Collector=holder, Controller=local.S("controller"), Basis=local.S("basis","opening")};
            var recipients = new SortedSet<string>(Claimants(region), StringComparer.Ordinal);
            foreach (var pair in input.Opening.Polities)
            {
                string predecessor = pair.Value.Predecessor;
                if (!string.IsNullOrEmpty(predecessor) && input.Opening.Polities[predecessor].Seat==rid)
                    recipients.Add(pair.Key);
            }
            foreach (string pid in recipients)
            {
                var s = SignalFor(address, PolityAddress(pid), "civil_alignment");
                s.Values.Text["region"] = rid;
                s.Values.Text["collector"] = holder;
                s.Values.Text["controller"] = local.S("controller");
                s.Values.Numbers["since"] = local.N("since");
                s.Values.Numbers["strategic_pressure"]=local.N("outstanding_pressure");
                s.Values.Numbers["maintained_guard"]=local.N("maintained_guard");
                if(CabinetOpportunities.Enabled(input))CabinetOpportunities.AttachLocalReceipts(input,s);
                plan.Signals.Add(s);
            }
        }

        private static void UpdateKnowledge(MonthInput input, Reports reports, DomainPlan plan, string pid, string rid)
        {
            string recipient = PolityAddress(pid);
            string origin = RegionAddress(rid);
            var alignment = reports.Read(recipient, "civil_alignment", origin);
            var survey = reports.Read(recipient, "regional_return", origin);
            // Both are district-level public statistics. A newer local survey
            // can establish authority even if a separate political summary did not arrive.
            if (survey != null && survey.Values.S("region") == rid &&
                input.Opening.Polities.ContainsKey(survey.Values.S("collector")) &&
                (alignment == null || survey.SourceMonth > alignment.SourceMonth))
                alignment = survey;
            var record = plan.State.Row("known/" + ValueKey(pid,rid));
            var condition = reports.Read(recipient, "historical_condition_report", origin);
            if (condition != null && condition.Values.S("region") == rid &&
                condition.Values.N("source_month", -1) == condition.SourceMonth &&
                condition.SourceMonth > record.N("condition_source_month", -1))
            {
                record.Text["civil_observation"] = condition.Id;
                record.Text["civil_proposal"] = condition.Values.S("proposal");
                record.Numbers["condition_source_month"] = condition.SourceMonth;
                record.Numbers["condition_received_month"] = condition.ReceivedMonth;
                record.Numbers["condition_observed_month"] = condition.Values.N("last_month", -1);
                record.Numbers["observed_shortfall"] = condition.Values.N("hunger_shortfall");
            }
            if (alignment != null && alignment.SourceMonth > record.N("source_month",-1) &&
                alignment.Values.S("region")==rid && input.Opening.Polities.ContainsKey(alignment.Values.S("collector")))
            {
                string holder=alignment.Values.S("collector");
                if (record.S("collector")==pid && holder!=pid)
                    record.Numbers["lost_at"] = input.Month;
                if (holder==pid) record.Numbers.Remove("lost_at");
                record.Text["collector"] = holder;
                record.Text["controller"] = alignment.Values.S("controller");
                if(CabinetOpportunities.Enabled(input)) record.Text["authority_observation"]=alignment.Id;
                record.Numbers["source_month"] = alignment.SourceMonth;
            }
            var taxes = reports.Read(recipient, "tax_arrived", origin);
            if (taxes==null || taxes.Values.S("region")!=rid || taxes.Values.S("polity")!=pid ||
                taxes.SourceMonth<=record.N("fiscal_month",-1)) return;
            long amount=taxes.Values.N("amount",taxes.Values.N("silver"));
            if (amount<=0) return;
            record.Numbers["fiscal_month"] = taxes.SourceMonth;
            record.Numbers["tax_received"] = amount;
            var s=SignalFor(recipient,origin,"fiscal_capacity");
            s.Values.Text["region"] = rid;
            s.Values.Text["polity"] = pid;
            s.Values.Numbers["fiscal_month"] = taxes.SourceMonth;
            s.Values.Numbers["tax_received"] = amount;
            s.Values.Numbers["latest_departure_month"]=taxes.Values.N("latest_departure_month",taxes.SourceMonth);
            s.Values.Refs.AddRange(taxes.Values.Refs);
            plan.Signals.Add(s);
        }

        private static void Authorize(DomainPlan plan, string kind, string pid, string rid,
                                      int month, long limit, string basis, bool recovery=false)
        {
            plan.Policies.Add(new Policy {Kind=kind, Polity=pid, Region=rid, Limit=limit,
                Purpose=kind=="tax"?"civil_levy":recovery?"recovery_service":"food_relief", StartMonth=month, EndMonth=month, Basis=basis});
        }

        private static void PlanCabinet(MonthInput input, Reports known, DomainPlan plan, string pid, PolitySpec spec)
        {
            int month=input.Month;
            string address=PolityAddress(pid);
            var cabinet=plan.State.Row("cabinet/"+pid);
            foreach (string rid in input.Opening.Regions.Keys)
                UpdateKnowledge(input,known,plan,pid,rid);
            var funds=known.Read(address,"treasury_statement",Treasury(pid));
            bool current=funds!=null && month-funds.SourceMonth<=3 && funds.Values.S("polity")==pid;
            long cash=current?Math.Max(0,funds.Values.N("available_silver")):0;
            int cashMonth=current?funds.SourceMonth:0;
            if (cabinet.N("active")==0)
            {
                if (string.IsNullOrEmpty(spec.Predecessor) || cash<2 ||
                    known.Read(address,"regional_return",RegionAddress(spec.Seat))==null) return;
                var formerCapital=input.Opening.Polities[spec.Predecessor].Seat;
                var reported=plan.State.Row("known/"+ValueKey(pid,formerCapital));
                var actual=reported.S("controller");
                if (actual.Length==0 || actual==spec.Predecessor) return;
                cabinet.Numbers["active"]=1;
                var f=new Fact{Topic="aggregate_successor_declared",Subject=pid,Basis="known-seat/"+formerCapital};
                f.Text["predecessor"]=spec.Predecessor;
                f.Numbers["source_month"]=reported.N("source_month");
                plan.Facts.Add(f);
            }
            MacroDiplomacy.Consider(input,plan,spec,cabinet,cash);
            var candidates=new List<Candidate>();
            Record agenda=null;
            input.CivilAgenda?.TryGetValue(address,out agenda);
            bool compareInterests=CabinetOpportunities.Enabled(input);
            var interests=compareInterests?CabinetOpportunities.Read(input,pid):null;
            bool useReceipts=compareInterests && input.Options.Parameters.TryGetValue("outcome_feedback",out var feedback) &&
                feedback.N("enabled")==1 && feedback.N("cabinet_receipt_order",1)==1;
            var lastPayments=useReceipts?CabinetOpportunities.LastPayments(input,pid):null;
            foreach (var pair in input.Opening.Regions)
            {
                string rid=pair.Key;
                CabinetOpportunities.Interest interest=null;
                if(compareInterests)interests.TryGetValue(rid,out interest);
                if (!Claimants(pair.Value).Contains(pid) && interest==null) continue;
                var report=known.Read(address,"regional_return",RegionAddress(rid));
                if (report==null || month-report.SourceMonth>3 || report.Values.S("region")!=rid) continue;
                var district=plan.State.Row("known/"+ValueKey(pid,rid));
                bool holder=district.S("collector",report.Values.S("collector"))==pid;
                string source="regional-return/"+rid+"/"+Num(report.SourceMonth);
                long tax=report.Values.N("available_silver");
                if (holder && tax>0) Authorize(plan,"tax",pid,rid,month,Math.Min(3,tax),source);
                long need=report.Values.N("food_need");
                var recovery=known.Read(address,"local_recovery_return",RegionAddress(rid));
                bool serviceNeeded=recovery!=null && month-recovery.SourceMonth<=4 &&
                    recovery.Values.S("controller")==pid && recovery.Values.N("recovery_need")>0;
                if(serviceNeeded) need=Math.Max(need,recovery.Values.N("recovery_need"));
                if (need<=0) continue;
                var campaign=plan.State.Row("campaign/"+ValueKey(pid,rid));
                long confirmed=district.N("fiscal_month",-100);
                long anchor=Math.Max(campaign.N("opened",-100),confirmed);
                long observed=district.N("condition_observed_month",-1);
                bool corroborated=district.S("civil_proposal")=="civil_supply_review" && district.N("observed_shortfall")>0
                    && observed>=0 && observed<=district.N("condition_source_month") && month-observed<=4;
                bool external=district.S("controller",report.Values.S("controller"))!=pid;
                bool paysService=serviceNeeded && report.Values.N("food_need")<need;
                Observation payment=null;
                if(useReceipts)lastPayments.TryGetValue((rid,paysService?"recovery_service":"food_relief"),out payment);
                candidates.Add(new Candidate{Region=rid, LastPaidMonth=payment?.SourceMonth??0, PaymentReceipt=payment?.Id??"",
                    Reviewed=agenda!=null && agenda.Refs.Contains(report.Id),
                    External=external, Mandate=holder||!external?2:0,
                    Interest=interest, SurveyId=report.Id, ControlReport=district.S("authority_observation"),
                    RecoveryReport=serviceNeeded?recovery.Id:"", Need=need, Recovery=paysService, ObservedShortage=corroborated, CompletedService=serviceNeeded && (recovery.Values.N("grant/"+pid)>0 ||
                        recovery.Values.S("sponsor")==pid && recovery.Values.N("grant_sessions")>0),
                    Grant=spec.N(holder?"home_grant":"challenger_grant",holder?2:5),
                    ReportMonth=report.SourceMonth, Basis=serviceNeeded && report.Values.N("food_need")<need?recovery.Id:source, Incumbent=holder,
                    Confirmed=month-confirmed<=3, Rejected=month-district.N("lost_at",-100)<3,
                    Continuing=campaign.N("last_plan",-2)==month-1 && month-anchor<=spec.N("persistence",1),
                    ResponseMonth=(int)district.N("source_month",0)});
            }
            string priority=spec.S("priority","seek_commissions");
            candidates.Sort((a,b)=>
            {
                if(compareInterests && a.Rejected==b.Rejected && a.Stake!=b.Stake)
                    return b.Stake.CompareTo(a.Stake);
                return CompareCandidates(priority,a,b);
            });
            long outstanding=0;
            // Treasury surveys use the opening balance of their source month.
            // Its own allocations may still be on the way to the next survey.
            for (int m=Math.Max(1,month-3);m<month;m++)
                if (m>=cashMonth && cabinet.N("pledge_month/"+Num(m%3),-1)==m)
                    outstanding=checked(outstanding+cabinet.N("pledge/"+Num(m%3)));
            long available=Math.Min(spec.N("aid_ceiling",10),Math.Max(0,cash-spec.N("reserve",1)-outstanding));
            long ceiling=available;
            available-=MacroPolitics.Choose(input,plan,spec,cabinet,available);
            var selected=new HashSet<string>(StringComparer.Ordinal);
            var summary=new Fact {Topic="aggregate_cabinet_plan",Subject=pid,Basis="treasury/"+pid+"/"+Num(cashMonth)};
            summary.Text["strategy"]=priority;
            summary.Numbers["budget"]=ceiling;
            summary.Numbers["outstanding"]=outstanding;
            if(agenda!=null)
            {
                summary.Numbers["civil_review_day"]=agenda.N("day");
                summary.Numbers["reviewed_requests"]=candidates.Count(c=>c.Reviewed);
            }
            int rank=0;
            foreach (var item in candidates)
            {
                rank++;
                Fact voucher=null;
                if(compareInterests)
                {
                    voucher=new Fact{Topic="cabinet_opportunity_rank",Subject=pid,Basis=item.SurveyId};
                    voucher.Text["region"]=item.Region;
                    voucher.Text["decision"]="not_authorized";
                    voucher.Numbers["rank"]=rank;
                    voucher.Numbers["budget_before"]=available;
                    voucher.Numbers["slots_before"]=Math.Max(0,spec.N("partners",2)-selected.Count);
                    voucher.Numbers["external"]=item.External?1:0;
                    voucher.Numbers["mandate"]=item.Mandate;
                    voucher.Numbers["import_interest"]=item.Interest?.Imports??0;
                    voucher.Numbers["arrival_interest"]=item.Interest?.Arrivals??0;
                    voucher.Numbers["fiscal_interest"]=item.Interest?.Fiscal??0;
                    voucher.Numbers["service_interest"]=item.Interest?.Service??0;
                    voucher.Numbers["stake"]=item.Stake;
                    voucher.Numbers["authorized"]=0;
                    voucher.Refs.Add(item.SurveyId);
                    if(useReceipts)
                    {
                        voucher.Numbers["last_known_paid_month"]=item.LastPaidMonth;
                        if(item.PaymentReceipt.Length>0)
                        {
                            voucher.Text["last_payment_receipt"]=item.PaymentReceipt;
                            voucher.Refs.Add(item.PaymentReceipt);
                        }
                    }
                    foreach(var id in new[]{item.ControlReport,item.RecoveryReport})
                        if(id.Length>0 && !voucher.Refs.Contains(id))voucher.Refs.Add(id);
                    if(item.Interest!=null)voucher.Refs.AddRange(item.Interest.Basis.Where(id=>!voucher.Refs.Contains(id)));
                    plan.Facts.Add(voucher);
                }
                summary.Numbers["need/"+item.Region]=item.Need;
                if (item.ObservedShortage)
                    summary.Text["civil_observation/"+item.Region]=plan.State.Rows["known/"+ValueKey(pid,item.Region)].S("civil_observation");
                if (item.Rejected)
                {
                    if(voucher!=null)voucher.Text["reason"]="local_changed_collector";
                    summary.Text["decision/"+item.Region]="local_changed_collector";
                    summary.Numbers["observation/"+item.Region]=item.ResponseMonth;
                    continue;
                }
                if(compareInterests && item.External && item.Stake==0)
                {
                    voucher.Text["reason"]="no_observed_interest";
                    continue;
                }
                if (selected.Count>=spec.N("partners",2) || available<=0)
                {
                    if(voucher!=null)voucher.Text["reason"]=available<=0?"budget_spent":"partners_filled";
                    continue;
                }
                long amount=Math.Min(available,Math.Min(item.Need,item.Grant));
                if (amount<=0)
                {
                    if(voucher!=null)voucher.Text["reason"]="no_authorized_amount";
                    continue;
                }
                if(voucher!=null)
                {
                    voucher.Text["decision"]="authorized";
                    voucher.Text["reason"]=item.Continuing?"continue_service":"fund_service";
                    voucher.Numbers["authorized"]=amount;
                }
                Authorize(plan,"relief",pid,item.Region,month,amount,item.Basis,item.Recovery);
                summary.Numbers["grant/"+item.Region]=amount;
                summary.Text["decision/"+item.Region]=item.Continuing?"continue_service":"fund_service";
                selected.Add(item.Region);
                available-=amount;
                var campaign=plan.State.Row("campaign/"+ValueKey(pid,item.Region));
                if (campaign.N("last_plan",-2)!=month-1) campaign.Numbers["opened"]=month;
                campaign.Numbers["last_plan"]=month;
            }
            var previous=cabinet.Refs;
            bool redirected=false;
            foreach (var old in previous.Where(r=>!selected.Contains(r)))
            {
                string reason=summary.S("decision/"+old,ceiling==0?"no_known_spending_capacity":"needs_or_priorities_changed");
                summary.Text["displaced/"+old]=reason;
                if (reason=="local_changed_collector") redirected=true;
            }
            summary.Text["stance"]=ceiling==0?"hold_reserve":redirected?"change_partners":
                previous.Any(selected.Contains)?"continue_services":priority;
            cabinet.Text["stance"]=summary.S("stance");
            cabinet.Numbers["budget"]=ceiling;
            cabinet.Numbers["pledge_month/"+Num(month%3)]=month;
            cabinet.Numbers["pledge/"+Num(month%3)]=ceiling-available;
            cabinet.Refs.Clear();
            cabinet.Refs.AddRange(selected.OrderBy(r=>r,StringComparer.Ordinal));
            plan.Facts.Add(summary);
        }

        public static DomainPlan Plan(MonthInput input)
        {
            var plan=new DomainPlan {State=CopyState(input.State)};
            var control=plan.State.Row("period");
            if (input.Month<=control.N("last_month"))
            {
                foreach (string rid in input.Opening.Regions.Keys)
                {
                    var area=plan.State.Row("district/"+rid);
                    plan.Jurisdictions[rid]=new Jurisdiction {Region=rid,LegalPolity=area.S("legal_polity"),
                        Controller=area.S("controller"),Collector=area.S("collector"),Basis=area.S("basis","opening")};
                }
                return plan;
            }
            var known=new Reports(input);
            foreach (var region in input.Opening.Regions)
                PlanDistrict(input,known,plan,region.Key,region.Value);
            foreach (var polity in input.Opening.Polities)
                PlanCabinet(input,known,plan,polity.Key,polity.Value);
            control.Numbers["last_month"]=input.Month;
            return plan;
        }
    }
}
