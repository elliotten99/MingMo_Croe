using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.LocalContact;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // An optional second registration for the same undivided holding.
        // Refs list competing claims, never a ranking or implicit kinship.
        // Its principal also supplies the first recipient's person binding.
        private const string BequestOption = "v5/bequest/";
        private readonly SortedDictionary<string,Record> bequests =
            new SortedDictionary<string,Record>(StringComparer.Ordinal);

        private readonly Dictionary<string,string[]> householdClaims =
            new Dictionary<string,string[]>(StringComparer.Ordinal);

        private void OpenBequests()
        {
            foreach (var item in options.Parameters.Where(p => p.Key.StartsWith(BequestOption,StringComparison.Ordinal)))
            {
                string rid = item.Key.Substring(BequestOption.Length);
                var b = item.Value;
                string events = Continuity.VitalClock.Event + rid + "/";
                if (!estateBindings.TryGetValue(rid,out var first) || b == null)
                    throw new ArgumentException("Household claims require a registered estate: "+rid);

                var previous = CoverageAnchor(first.S("principal"));
                var people = new HashSet<string>(StringComparer.Ordinal) { first.S("principal") };
                var presences = new HashSet<string>(StringComparer.Ordinal) { previous.S("presence") };
                void Register(string owner, string[] claims)
                {
                    foreach (string person in claims)
                        if (!people.Add(person) ||
                            !options.Parameters.TryGetValue(SyntheticResidentCoveragePrefix+person,out var member) ||
                            !presences.Add(member.S("presence")) || member.S("region") != rid ||
                            member.S("household") != previous.S("household") || member.S("contact") == "" ||
                            member.S("obligation") != EstateLine+owner)
                            throw new ArgumentException("Ambiguous household registration: "+rid);
                    householdClaims.Add(owner,claims);
                }

                // A household may record claims without any proof of another
                // title holder, let alone another physical loss.
                if (b.S("source") == "synthetic_household_claims" && b.Text.Count == 1 && b.Numbers.Count == 0)
                {
                    Register(EstateOwner(rid),b.Refs.ToArray());
                    continue;
                }
                if (b.S("source") != "synthetic_named_vital_slot" || b.Text.Count != 5 || b.Numbers.Count != 3 ||
                    !b.S("event").StartsWith(events,StringComparison.Ordinal) ||
                    !int.TryParse(b.S("event").Substring(events.Length),out int day) ||
                    b.S("event") != events + Number(day) || day <= int.Parse(first.S("event").Substring(events.Length)) ||
                    b.N("ordinary_ordinal") < 1 || b.N("through_day") < 1 ||
                    b.S("scope") != "title_only" && b.S("scope") != "title_and_collected_silver" ||
                    !options.Parameters.TryGetValue(SyntheticResidentCoveragePrefix+b.S("principal"),out var next) ||
                    next.N("slot") != b.N("slot",-1) ||
                    !b.S("deed").StartsWith(ControlledTitleReview.DeedPrefix,StringComparison.Ordinal) ||
                    !options.Parameters.TryGetValue(b.S("deed"),out var d) || d == null ||
                    d.S("holder") != first.S("recipient") || d.S("principal") != b.S("principal") ||
                    d.S("region") != rid || d.S("presence") != next.S("presence") ||
                    d.N("right_version") != 2 || d.S("parcel_id") != rid+"/holding")
                    throw new ArgumentException("Missing second household or title registration: "+rid);

                Register(EstateOwner(rid),new[] { b.S("principal") });
                Register(d.S("holder"),b.Refs.ToArray());

                // A third legal account must exist separately at opening. It
                // never contributes people, confers office or funds a claim.
                var binding = EnvironmentRules.CloneRecord(b);
                if (b.Refs.Count == 1)
                {
                    string recipient = "private:"+rid+":land_successor";
                    if (!opening.PrivateHolders.TryGetValue(recipient,out var h) || h.Region != rid ||
                        h.Role != "land_successor" || h.OpeningSilver != 0)
                        throw new ArgumentException("Missing separate successor account: "+rid);
                    binding.Text.Add("recipient",recipient);
                }
                bequests.Add(rid,binding);
            }
        }

        private IEnumerable<(string Region,string Owner,string Id,Record Binding)> EstateCases()
        {
            foreach (var pair in estateBindings)
            {
                string rid = pair.Key, next = pair.Value.S("recipient");
                yield return (rid,EstateOwner(rid),EstateId(rid),pair.Value);
                if (bequests.TryGetValue(rid,out var b)) yield return (rid,next,EstateLine+next,b);
            }
        }

        // Resolve before iterating residents. If and only if the sole loss
        // is identified, it cannot also break custody of another living slot.
        private string NamedEstateLoss(Account residents, Record vital, int day)
        {
            if (!estateBindings.TryGetValue(residents.Id,out var binding)) return null;
            if (bequests.TryGetValue(residents.Id,out var next) &&
                next.S("event") == Continuity.VitalClock.Event+residents.Id+"/"+Number(day))
                binding = next;
            string person = binding.S("principal");
            return FreezeEstate(residents,person,vital,day) ? person : null;
        }

        private Record EstateRegistration(string region, string person)
        {
            if (estateBindings.TryGetValue(region,out var first) && first.S("principal") == person) return first;
            if (bequests.TryGetValue(region,out var second) && second.S("principal") == person) return second;
            return null;
        }

        private bool PreviousTitleApplied(string region, Record parcel, Record b, int day)
        {
            if (b == estateBindings[region]) return parcel.N("inheritance_started") == 0;
            string id = EstateId(region);
            var rows = state.Domains["land"].Rows;
            return parcel.S("inheritance_case") == id && parcel.N("right_version") == 2 &&
                rows.TryGetValue("case/"+id,out var claim) && claim.S("status") == "applied" &&
                rows.TryGetValue("return/"+id,out var result) && result.S("result") == "applied" &&
                result.S("to") == parcel.S("title_owner") && result.S("parcel_id") == parcel.S("parcel_id") &&
                result.N("executed_day") > 0 && result.N("executed_day") < day;
        }

        // A missing witness of presence is not a death or a waiver. Never
        // award a contested holding to whoever happened to remain observable.
        private string BequestHold(WorldState w, string rid, string owner)
        {
            if (!householdClaims.TryGetValue(owner,out var claims)) return "";
            if (claims.Length == 0) return "no_registered_claim";
            if (claims.Length > 1) return "competing_claims";
            string person = claims[0];
            var account = w.Accounts[rid];
            if (account.S(ResidentIdentityOutcome+person) == NamedLoss) return "recipient_deceased";
            return account.N(ActiveResident+person) > 0 && account.S(ResidentCustodyBasis+person) != "" &&
                account.S(ResidentIdentityOutcome+person) == "" ? "" : "recipient_unverified";
        }
    }
}
