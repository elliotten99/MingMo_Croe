using System;
using System.Collections.Generic;
using MingMo.Core.People.Decisions;
using MingMo.Core.People.Nature;

namespace MingMo.Core
{
    public static partial class Economy
    {
        private sealed partial class Market
        {
            private bool VoluntaryHousing => Game.ReadBaseline(input.Options) == Game.WorldBaseline &&
                input.Opening.Metadata.S("atlas") == Spatial.Atlas.Model &&
                (!input.Options.Parameters.TryGetValue("v5/autonomy", out var mode) || mode.N("enabled", 1) == 1) &&
                (!input.Options.Parameters.TryGetValue(ResidentMobilityRules.Policy, out var policy) || policy.N("enabled", 1) == 1);

            private bool HousingMail(Observation note)
            {
                long cut = (input.Month - 1L) * 30;
                long received = note.Values.N("post_received_day");
                return note.Status == "received" && !string.IsNullOrWhiteSpace(note.Id) && note.SourceMonth > 0 &&
                    note.Values.N("as_of") == note.SourceMonth && note.ReceivedMonth > note.SourceMonth &&
                    note.ReceivedMonth < input.Month && received > (note.ReceivedMonth - 1L) * 30 &&
                    received <= note.ReceivedMonth * 30L && note.Values.N("post_readable_day") == received + 1 &&
                    received < cut && note.Values.N("post_expires_day", long.MaxValue) >= input.Month * 30L;
            }

            private bool HousingReply(string source, Observation reply)
            {
                var v = reply.Values;
                return HousingMail(reply) && v.S("origin") == source && reply.Source == "region:" + v.S("destination") &&
                    v.Refs.Count > 0 && v.N("requested") > 0 && v.N("offered", -1) >= 0 &&
                    v.N("declined", -1) >= 0 && v.N("requested") - v.N("offered") == v.N("declined");
            }

            // One local group seeks a single destination per cutoff. A public
            // offer is information, never a right to occupy or a personal letter.
            private Fact ChooseShelter(string source, Record board, long people, Dictionary<string, Bid> options,
                Dictionary<string, Observation> replies, List<Observation> withdrawn, string home = "")
            {
                int day = checked(input.Month * 30);
                string scope = home == "" ? "unsheltered" : "from/" + home;
                string actor = "group:shelter/" + source + "/" + scope;
                var group = new PersonDecisionContext { ActorKind = DecisionActorKind.Group, ActorId = actor,
                    Address = actor, Resolution = "local-displaced-group", Day = day, RiskAversion = 1 };
                var evidence = new Fact { Topic = "displaced_group_choice", Subject = source, Basis = actor,
                    Text = { ["actor"] = actor, ["scope"] = scope },
                    Numbers = { ["demand"] = people, ["as_of"] = input.Month, ["mail_cutoff_day"] = day - 30 } };

                evidence.Numbers["group_people"] = board.N(scope);
                foreach (var prior in withdrawn)
                    if (home == "" || prior.Values.S("destination") == home) evidence.Refs.Add(prior.Id);

                // Synthetic day equivalents over one month. Food accessible here
                // gives waiting value even without a bed. Travel and old news
                // reduce expected sheltered days. No inbound food is consumed.
                long need = input.Accounts[source].Need;
                bool covered = need > 0 && board.N("grain_accessible") >= need && input.Accounts[source].Shortfall == 0;
                evidence.Numbers["food_covered"] = covered ? 1 : 0;
                var alternatives = new List<DecisionOpportunity> {
                    new DecisionOpportunity { Id = "wait", Action = "wait", PlaceId = source, TargetId = source,
                        Approach = "local", GoalId = "shelter", FromDay = day, ThroughDay = day, Utility = covered ? 10 : 0 }
                };
                foreach (var bid in options.Values)
                {
                    if (bid.Amount <= 0 || home != "" && bid.Partner != home) continue;
                    var offer = bid.Offer;
                    int risk = 5 * Math.Max(0, input.Month - offer.SourceMonth - 2);
                    if (Enabled("migration_feedback_enabled") && replies.TryGetValue(offer.Source, out var response) &&
                        response.SourceMonth >= offer.SourceMonth && response.Values.N("declined") > 0)
                    {
                        // A refusal discounts this report, not later fresh terms.
                        risk += (int)(30m * response.Values.N("declined") / response.Values.N("requested"));
                        evidence.Refs.Add(response.Id);
                    }
                    alternatives.Add(new DecisionOpportunity {
                        Id = "visit/" + bid.Partner, Action = home == "" ? "seek_host" : "return_home",
                        PlaceId = bid.Partner, TargetId = bid.Partner, Approach = "petition", GoalId = "shelter",
                        FromDay = day, ThroughDay = day, BusinessKey = offer.Id,
                        Utility = 30 - (int)Math.Min(30, bid.Path.Days), Risk = risk
                    });
                    evidence.Refs.Add(offer.Id);
                }
                evidence.Numbers["alternatives"] = alternatives.Count - 1;
                var decision = PersonDecision.Select(group, alternatives);
                evidence.Text["choice"] = decision.Intent.Action;
                evidence.Text["target"] = decision.Intent.TargetId;
                evidence.Text["intent"] = decision.Intent.Id;
                foreach (var e in decision.Evaluations) evidence.Numbers["score/" + e.OpportunityId] = e.Score;
                result.Facts.Add(evidence);
                return evidence;
            }
        }
    }
}
