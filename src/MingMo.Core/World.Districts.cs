using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MingMo.Core.Spatial;

namespace MingMo.Core
{
    // Recorded only in continuous-world checkpoints. Unlike a withheld letter,
    // a review change has neither a recipient nor a claim on any pool.
    public sealed class DistrictReviewChange : Intervention
    {
        public bool Combine;
    }

    public sealed partial class World
    {
        public const string DistrictOption = "v5/districts";
        private const string DistrictRule = "settlement-district/1";
        private const string DistrictPrefix = "settlement/";
        private bool combineDistricts = true;
        private bool ReviewEnabled => state.Interventions.OfType<DistrictReviewChange>().LastOrDefault()?.Combine ?? combineDistricts;

        // Counterfactual on the same native checkpoint. Takes effect on reviews,
        // never on an already committed month or a pending P1.
        public void SetDistrictReview(bool combine,string key)
        {
            RequireWorldClock();
            RequireClosedDay();
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Missing district review key");
            var previous=state.Interventions.Find(i=>i.Key==key);
            if (previous!=null)
            {
                if (!(previous is DistrictReviewChange change) || change.Combine!=combine)
                    throw new InvalidOperationException("Conflicting district review key");
                return;
            }
            state.Interventions=new List<Intervention>(state.Interventions) {
                new DistrictReviewChange { Day=Day,Key=key,Combine=combine }
            };
        }

        private SortedDictionary<string,Fact> initialDistricts;

        private void OpenDistricts()
        {
            if (options.Parameters.TryGetValue(DistrictOption, out var setting))
            {
                if (setting == null || setting.Numbers.Count != 1 || setting.Text.Count != 0 ||
                    setting.Refs.Count != 0 || setting.N("enabled", -1) < 0 || setting.N("enabled") > 1)
                    throw new ArgumentException("Expected v5/districts with enabled = 0 or 1");
                combineDistricts = setting.N("enabled") == 1;
            }
            initialDistricts = DistrictReview(null, null);
        }

        private static string DistrictVersion(IEnumerable<Fact> members, string field) =>
            WorldSave.Digest(DistrictRule, members.Select(m => new [] {m.Subject, m.S(field)}).ToArray());

        private SortedDictionary<string,Fact> DistrictPlan(int month)
        {
            if (month == 0) return initialDistricts;
            var prior = state.Batches[month];
            if (!prior.Facts.TryGetValue("districts", out var rows))
            {
                // Imported cut. Historical months did not have a partition.
                // Keep native account identities until a fresh review can close.
                var legacy = new SortedDictionary<string,Fact>(StringComparer.Ordinal);
                foreach (var id in opening.Regions.Keys)
                    legacy.Add(id, new Fact { Subject=id, Text={ ["next_group"]=DistrictPrefix+id,
                        ["next_reason"]="legacy_cut", ["reason"]="legacy_cut", ["candidate"]=DistrictPrefix+id } });
                return legacy;
            }
            var result = new SortedDictionary<string,Fact>(StringComparer.Ordinal);
            foreach (var f in rows.Where(f => f.Topic=="district_member")) result.Add(f.Subject,f);
            if (!result.Keys.SequenceEqual(opening.Regions.Keys))
                throw new InvalidDataException("Incomplete district coverage");
            return result;
        }

        // Recompute only at a safe boundary. A centre is protected by its
        // documented opening role, current office or sufficient local scale.
        // All numeric thresholds are design parameters in simulation units.
        private SortedDictionary<string,Fact> DistrictReview(Batch batch, SortedDictionary<string,Fact> prior)
        {
            int day = batch?.CutoffExclusive ?? 0;
            var plan = new SortedDictionary<string,Fact>(StringComparer.Ordinal);
            var hubs = Atlas.Reference.Hubs;
            bool combine = ReviewEnabled;
            var seats = new HashSet<string>(opening.Polities.Values.Where(p=>p.Active).Select(p=>p.Seat), StringComparer.Ordinal);
            var traffic = new Dictionary<(string,string),long>();
            if (batch != null)
                foreach (var ticket in batch.SettledFlows)
                {
                    var flow = state.FlowPools[ticket];
                    if (flow.Kind!="trade" && flow.Kind!="fiber_trade" && flow.Kind!="migration") continue;
                    var a = DistrictLocation(flow.Origin);
                    var b = DistrictLocation(flow.Destination);
                    if (a == b || !opening.Regions.ContainsKey(a) || !opening.Regions.ContainsKey(b)) continue;
                    traffic.TryGetValue((a,b),out var n);
                    traffic[(a,b)] = traffic[(b,a)] = checked(n+1);
                }
            foreach (string id in opening.Regions.Keys)
            {
                var account = state.Accounts[id];
                var office = state.Jurisdictions[id];
                hubs.TryGetValue(id, out string hub);
                var role = DistrictCentres.At(hub ?? "", opening.StartYear);
                var f = new Fact { Topic="district_member", Subject=id,
                    Text={ ["hub"]=hub ?? "", ["centre_unit"]=role.Unit, ["role"]=role.Role,
                        ["controller"]=office.Controller, ["collector"]=office.Collector },
                    Numbers={ ["review_day"]=day, ["residents"]=account.People, ["local_silver"]=account.Silver,
                        ["net_migration"]=checked(account.MigrationIn-account.MigrationOut) } };
                // Opening evidence cannot predict a later conquest. Administrative
                // and commercial changes are assessed from closed World records.
                bool changed = office.Controller != opening.Regions[id].Controller;
                string reason = !combine ? "individual_control" : seats.Contains(id) ? "seat" :
                    changed ? "authority_change" : role.Role!="" ? "dated_centre" :
                    account.People >= 240 || account.Silver >= 100 ? "local_scale" : "";
                f.Text["reason"] = reason;
                plan.Add(id, f);
            }
            var centres = new HashSet<string>(plan.Where(p=>p.Value.S("reason")!="").Select(p=>p.Key), StringComparer.Ordinal);
            var neighbours = opening.Routes.Values.ToLookup(r=>r.Origin, StringComparer.Ordinal);
            foreach (var pair in plan)
            {
                string id = pair.Key;
                var f = pair.Value;
                string candidate = id;
                if (!centres.Contains(id))
                {
                    f.Text["reason"]="no_qualified_neighbour";
                    long best = long.MinValue;
                    foreach (var route in neighbours[id])
                    {
                        string to = route.Destination;
                        if (!centres.Contains(to) || f.S("controller") != plan[to].S("controller") ||
                            f.S("collector") != plan[to].S("collector") ||
                            !opening.Routes.TryGetValue(to+">"+id, out var back)) continue;
                        int travel = Math.Max(route.TravelDays,back.TravelDays);
                        if (travel > 24 || !DistrictOpen(route.Id,day) || !DistrictOpen(back.Id,day)) continue;
                        traffic.TryGetValue((id,to),out long completed);
                        bool contact = opening.Regions[id].MarketContacts.Contains(to);
                        if (!contact && completed == 0) continue;
                        long score = Math.Min(6,completed)*3 - travel;
                        if (score < best || score == best && string.CompareOrdinal(to,candidate) >= 0) continue;
                        candidate=to;
                        best=score;
                        f.Text["reason"]="accessible_partner";
                        f.Text["corridor"]=route.Corridor;
                        f.Numbers["service_days"]=travel;
                        f.Numbers["delivered_tickets"]=completed;
                    }
                }
                string target=DistrictPrefix+candidate;
                f.Text["candidate"]=target;
                string active=prior==null ? target : prior[id].S("next_group");
                f.Text["group"]=active;
                f.Numbers["review_month"]=batch?.Month ?? 0;
                f.Text["next_group"]=prior==null ? target : ConfirmDistrict(f,prior[id]);
            }
            // A new centre must first stand alone. Do not detach a hub while
            // other members are still in their own confirmation windows.
            foreach (var f in plan.Values)
            {
                string target=f.S("next_group").Substring(DistrictPrefix.Length);
                if (plan[target].S("next_group")!=DistrictPrefix+target)
                    f.Text["next_group"]=f.S("group");
            }
            foreach (var f in plan.Values)
            {
                string target=f.S("next_group").Substring(DistrictPrefix.Length);
                plan[target].Text["next_group"]=DistrictPrefix+target;
            }
            string version=DistrictVersion(plan.Values,"group"), next=DistrictVersion(plan.Values,"next_group");
            foreach (var f in plan.Values)
            {
                if(prior!=null && f.S("next_group")!=f.S("candidate"))
                {
                    // The anchor guard can veto a move. Do not count a veto
                    // as a real reversal when assessing the next cut.
                    RememberChange(f,prior[f.Subject],false);
                }
                f.Basis=version;
                f.Text["next_reason"]=f.S("next_group")==f.S("candidate") ? f.S("reason")
                    : prior[f.Subject].S("next_reason");
                f.Text["next_version"]=next;
            }
            return plan;
        }

        // A short round trip is evidence that the load may be alternating
        // at the review frequency. Require an extra observation before
        // moving again. Persistent changes can still be accepted.
        private const int ReviewWindow=2;

        private static string ConfirmDistrict(Fact current,Fact prior)
        {
            var active=current.S("group");
            var target=current.S("candidate");
            long streak=active==target ? 0 :
                prior.S("candidate")==target ? checked(prior.N("consecutive")+1) : 1;
            long required=ReviewWindow+(prior.N("alternations")>0 ? 1 : 0);
            current.Numbers["consecutive"]=streak;
            current.Numbers["required_reviews"]=required;
            RememberChange(current,prior,streak>=required);
            return streak>=required ? target : active;
        }

        private static void RememberChange(Fact current,Fact prior,bool changing)
        {
            long month=current.N("review_month"), last=prior.N("last_switch");
            bool reversal=changing && current.S("candidate")==prior.S("last_group") &&
                month-last<=ReviewWindow;
            current.Text["last_group"]=changing ? current.S("group") : prior.S("last_group");
            current.Numbers["last_switch"]=changing ? month : last;
            current.Numbers["alternations"]=reversal ? prior.N("alternations")+1 :
                changing ? 0 : prior.N("alternations");
        }

        private bool DistrictOpen(string edge,int day)
        {
            long at=CloseAt(day);
            return !IsClosed(edge,at) && LineLimit(edge,state)>0 &&
                (atlas==null || !atlas.Routes[edge].Steps.Any(s=>SegmentStopped(s.Link,at)));
        }

        private string DistrictLocation(string id) =>
            state.Accounts.TryGetValue(id,out var holder) ? holder.Location : id;
    }
}
