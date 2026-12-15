using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    internal sealed class ResidentCoverageChange : Intervention
    {
        public ResidentCoverageChange() {}
        public string Person = "";
        public long ExpectedVersion;
        public bool Materialize;
    }

    public sealed partial class World
    {
        public const string SyntheticResidentCoveragePrefix = "synthetic_resident_coverage/";
        private const string CoverageVersion = "resident_coverage_version";
        private const string DetailedResidents = "resident_coverage_detailed";
        private const string ActiveResident = "resident_coverage_active/";
        private const string LastResidentChange = "resident_coverage_last/";
        private const string ResidentCustodyBasis = "resident_coverage_custody_basis/";
        private const string ResidentIdentityOutcome = "resident_coverage_outcome/";
        private const string ResidentIdentityBasis = "resident_coverage_outcome_basis/";
        private const string ResidentParentGroupUnverified = "resident_coverage_group_unverified/";
        private const string ResidentMealDay = "resident_coverage_meal_day/";
        private const string ResidentMealNeed = "resident_coverage_meal_need/";
        private const string ResidentMealConsumed = "resident_coverage_meal_consumed/";
        private readonly SortedDictionary<string,List<string>> residentAnchors =
            new SortedDictionary<string,List<string>>(StringComparer.Ordinal);

        private void ValidateResidentCoverageAnchors()
        {
            var slots = new HashSet<(string Region,long Slot)>();
            foreach (var item in options.Parameters.Where(k=>k.Key.StartsWith(SyntheticResidentCoveragePrefix,StringComparison.Ordinal)))
            {
                var a = item.Value;
                string id = item.Key.Substring(SyntheticResidentCoveragePrefix.Length);
                if (!UsesDailyHouseholdFood || CompositionEnabled || QualificationTransportEnabled || a == null || string.IsNullOrWhiteSpace(id) || id.Contains("/") ||
                    a.S("source")!="synthetic_opening" || a.S("household").Length==0 ||
                    a.S("presence").Length==0 || !a.Numbers.TryGetValue("slot",out var slot) ||
                    !opening.Regions.TryGetValue(a.S("region"),out var region) ||
                    slot<0 || slot>=region.People || !slots.Add((region.Id,slot)))
                    throw new ArgumentException("Resident coverage needs a unique existing slot from an explicitly synthetic opening, with no overlapping census profile");
                string regionId=a.S("region");
                if(!residentAnchors.TryGetValue(regionId,out var people))
                    residentAnchors.Add(regionId,people=new List<string>());
                people.Add(id);
            }
            if (slots.Count>16) throw new ArgumentException("The bounded resident coverage fixture supports at most sixteen slots");
            ValidateControlledResidentStart(slots.Count);
        }

        private void RestrictCoverageProjection(MonthInput input)
        {
            var controlled=ControlledResidentProfile;
            if(residentAnchors.Count==0 && controlled==null)return;
            foreach(var key in input.Options.Parameters.Keys.Where(k=>
                k==LiveResidentCoverageOption || k.StartsWith(SyntheticResidentCoveragePrefix,StringComparison.Ordinal)).ToArray())
                input.Options.Parameters.Remove(key);
            string destination=controlled?.S("destination");
            foreach(var account in input.Accounts.Values)
            {
                if(!residentAnchors.ContainsKey(account.Id) && account.Id!=destination)continue;
                foreach(var key in account.Numbers.Keys.Where(IsPrivateCoverageField).ToArray())account.Numbers.Remove(key);
                foreach(var key in account.Text.Keys.Where(IsPrivateCoverageField).ToArray())account.Text.Remove(key);
            }
        }

        private static bool IsPrivateCoverageField(string key) =>
            key.StartsWith("resident_coverage_",StringComparison.Ordinal) ||
            key.StartsWith("resident_player_start_",StringComparison.Ordinal);

        private Record CoverageAnchor(string person)
        {
            if (!string.IsNullOrWhiteSpace(person) &&
                options.Parameters.TryGetValue(SyntheticResidentCoveragePrefix+person,out var anchor))
                return anchor;
            var controlled=ControlledResidentAnchor();
            if(controlled!=null && person==controlled.S("person"))return controlled;
            throw new InvalidOperationException("No committed resident coverage anchor");
        }

        private static Fact CoverageReceipt(ResidentCoverageChange change,Record anchor)
        {
            var result = new Fact { Topic="resident_coverage_changed", Subject=change.Person, Basis=change.Key };
            result.Text["source"] = anchor.S("source");
            result.Text["region"] = anchor.S("region");
            result.Text["household"] = anchor.S("household");
            result.Text["authority"] = change.Materialize ? "resident_detail" : "resident_group";
            result.Text["prior_person_history"] = "unknown";
            result.Numbers["day"] = change.Day;
            result.Numbers["previous_version"] = change.ExpectedVersion;
            result.Numbers["version"] = checked(change.ExpectedVersion+1);
            result.Refs.Add(anchor.S("presence"));
            if(anchor.S("contact").Length>0)result.Refs.Add(anchor.S("contact"));
            if(change.PoolId.Length>0)
            {
                result.Text["name"]="unknown";
                result.Text["action"]=change.Materialize?"self_representation_request":"self_release";
                result.Text["proof_scope"]="representation_only";
                if(anchor.S("parent_group").Length>0)result.Text["parent_group"]=anchor.S("parent_group");
                result.Refs.Add(change.PoolId);
            }
            if (anchor.S("obligation").Length>0) result.Refs.Add(anchor.S("obligation"));
            return result;
        }

        public Fact ChangeResidentCoverage(string person, string operationId, int day, long expectedVersion, bool materialize)
        {
            return ApplyResidentCoverageChange(new ResidentCoverageChange { Person=person, Key=operationId,
                Day=day, ExpectedVersion=expectedVersion, Materialize=materialize });
        }

        private Fact ApplyResidentCoverageChange(ResidentCoverageChange change)
        {
            RequireClosedDay();
            if (string.IsNullOrWhiteSpace(change.Key) || change.Key.Length>128)
                throw new ArgumentException("A stable bounded coverage operation ID is required");
            var anchor=CoverageAnchor(change.Person);
            bool live=anchor.S("source")==ControlledPlayerSource;
            if(live!=(change.PoolId.Length>0) || live && change.PoolId!=anchor.S("flow"))
                throw new InvalidOperationException("A controlled resident can only act through the originally bound player seat");
            var prior = state.Interventions.Find(x=>x.Key==change.Key);
            if (prior!=null)
            {
                if (prior is ResidentCoverageChange previous && previous.Person==change.Person &&
                    previous.Day==change.Day && previous.ExpectedVersion==change.ExpectedVersion &&
                    previous.Materialize==change.Materialize && previous.PoolId==change.PoolId)
                    return CoverageReceipt(previous,anchor);
                throw new InvalidOperationException("Conflicting coverage operation");
            }
            if (change.Day!=state.Day || state.Day<1 || (!live && change.Materialize && state.Month!=0))
                throw new InvalidOperationException("Coverage change needs the current committed day with verified resident custody");
            if (!live && anchor.S("contact").Length==0)
                throw new InvalidOperationException("Coverage change requires already established contact");

            var account = state.Accounts[anchor.S("region")];
            if(account.S(ResidentIdentityOutcome+change.Person).Length>0)
                throw new InvalidOperationException("A resident with unresolved or ended local custody cannot make a coverage change");
            if(live)VerifyControlledResidentAction(account,change);
            if (change.ExpectedVersion!=account.N(CoverageVersion))
                throw new InvalidOperationException("Resident coverage was already claimed or changed at this version");
            var activeKey = ActiveResident+change.Person;
            var changedKey = LastResidentChange+change.Person;
            if (account.N(changedKey)==state.Day || (account.N(activeKey)>0)==change.Materialize)
                throw new InvalidOperationException("The resident representation did not change or was already changed on this day");
            if (!change.Materialize && (anchor.S("obligation").Length>0 || anchor.N("clear_obligations")!=1))
                throw new InvalidOperationException("A live or unverified obligation prevents resident merge");

            long detail = checked(account.N(DetailedResidents)+(change.Materialize?1:-1));
            if (detail<0 || detail>account.People || (change.Materialize && anchor.N("slot")>=account.People))
                throw new InvalidOperationException("Resident coverage exceeds actual held population");
            var receipt = CoverageReceipt(change,anchor);
            // The one regional account owns both the detailed subset count and
            // the remaining group share. Neither creates new residents or food.
            account.Numbers[CoverageVersion]=receipt.N("version");
            account.Numbers[DetailedResidents]=detail;
            account.Numbers[changedKey]=state.Day;
            if(change.Materialize)
            {
                account.Numbers[activeKey]=state.Day;
                account.Text[ResidentCustodyBasis+change.Person]=receipt.Basis;
            }
            else
            {
                account.Numbers.Remove(activeKey);
                if(live)account.Numbers[ControlledPlayerReleased]=change.Day;
            }
            state.Interventions.Add(change);
            return receipt;
        }

        // Coverage changes are admitted on already closed days. A release
        // on the service day can therefore follow the performed shift. Keep
        // both receipt keys without restoring a detailed population slot.
        private ResidentCoverageChange CoverageAtService(string person,Account account,int day,out string merge)
        {
            merge="";
            ResidentCoverageChange atService=null, latest=null;
            foreach(var input in state.Interventions)
            {
                if(!(input is ResidentCoverageChange change) || change.Person!=person)continue;
                if(change.Day<day)atService=change;
                latest=change;
            }
            if(atService==null || !atService.Materialize ||
               atService.Key!=account.S(ResidentCustodyBasis+person) ||
               latest.Day!=account.N(LastResidentChange+person))return null;
            if(latest.Materialize)
            {
                if(latest!=atService || account.N(ActiveResident+person)!=latest.Day)return null;
            }
            else
            {
                if(latest.Day<day || account.N(ActiveResident+person)>0)return null;
                merge=latest.Key;
            }
            return atService;
        }

        // Developer evidence only; never sent as another character's knowledge.
        public Fact ReadResidentCoverage(string person)
        {
            var anchor = CoverageAnchor(person);
            var account = state.Accounts[anchor.S("region")];
            var result = new Fact { Topic="resident_coverage", Subject=person, Basis=anchor.S("presence") };
            result.Text["household"] = anchor.S("household");
            result.Text["source"] = anchor.S("source");
            string outcome=account.S(ResidentIdentityOutcome+person);
            result.Text["authority"] = outcome.Length>0?outcome:account.N(ActiveResident+person)>0 ? "resident_detail" :
                state.Month!=0 && account.N(LastResidentChange+person)!=state.Day ? "outside_verified_residence" : "resident_group";
            result.Text["prior_person_history"] = "unknown";
            if(anchor.S("source")==ControlledPlayerSource)
            {
                result.Text["name"]="unknown";
                result.Text["activity"]="unknown";
                result.Text["proof_scope"]="representation_only";
                if(anchor.S("parent_group").Length>0)
                {
                    result.Text["parent_group"]=anchor.S("parent_group");
                    result.Text["current_group"]=outcome.Length==0 && account.N(ResidentParentGroupUnverified+person)==0
                        ?anchor.S("parent_group"):"unknown";
                }
                result.Refs.Add(anchor.S("flow"));
            }
            result.Numbers["day"] = state.Day;
            result.Numbers["version"] = account.N(CoverageVersion);
            result.Numbers["people"] = account.People;
            result.Numbers["detailed"] = account.N(DetailedResidents);
            result.Numbers["group_remainder"] = checked(account.People-account.N(DetailedResidents));
            if (anchor.S("obligation").Length>0) result.Refs.Add(anchor.S("obligation"));
            if(outcome.Length>0)result.Refs.Add(account.S(ResidentIdentityBasis+person));
            return result;
        }

        public Fact ReadDetailedResidentRation(string person)
        {
            var anchor = CoverageAnchor(person);
            var account = state.Accounts[anchor.S("region")];
            long mealDay=account.N(RationDay);
            if (mealDay==0 || account.S(ResidentIdentityOutcome+person).Length>0 ||
                account.N(ResidentMealDay+person)!=mealDay) return null;
            var fact = new Fact { Topic="resident_ration_share", Subject=person,
                Basis=Key("household-ration-share",Number(mealDay),person) };
            fact.Refs.Add(Key("household-ration",Number(mealDay),account.Id));
            fact.Numbers["day"]=mealDay;
            fact.Numbers["need"]=account.N(ResidentMealNeed+person);
            fact.Numbers["consumed"]=account.N(ResidentMealConsumed+person);
            fact.Numbers["shortfall"]=fact.N("need")-fact.N("consumed");
            return fact;
        }

        private IEnumerable<string> AnchoredResidentIdentities(Account account)
        {
            var registered=residentAnchors.TryGetValue(account.Id,out var openingSlots)?openingSlots:Enumerable.Empty<string>();
            string bound=account.S(ControlledPlayerPerson);
            if(bound.Length>0)registered=registered.Append(bound);
            return registered;
        }

        private IEnumerable<string> ActiveResidentIdentities(Account account) =>
            AnchoredResidentIdentities(account).Where(person=>account.N(ActiveResident+person)>0);

        private const string DailyCoverageLoss = "resident_coverage_vital/";

        // A daily anonymous loss is enough to suspend an unverified claim.
        // Exhausting the person's actual class is the only proof of death.
        private void CloseDailyResidentExposure(Account account, Record row, int day)
        {
            if (row.N("deaths") == 0) return;
            string named = NamedEstateLoss(account,row,day);
            bool changed = false;
            foreach (var person in AnchoredResidentIdentities(account))
            {
                if (account.S(ResidentCustodyBasis + person) == "" ||
                    account.S(ResidentIdentityOutcome + person) != "") continue;
                string bucket = person == account.S(ControlledPlayerPerson) &&
                    account.N(ResidentParentGroupUnverified + person) == 0 ? account.S(ControlledPlayerGroup) : "";
                long exposed = row.N("exposed"), deaths = row.N("deaths");
                switch (bucket)
                {
                    case "clerical":
                        exposed = row.N("clerical");
                        deaths = row.N("clerical_deaths");
                        break;
                    case "other_qualified":
                    case "qualified":
                        exposed = row.N("qualified") - row.N("clerical");
                        deaths = row.N("qualified_deaths") - row.N("clerical_deaths");
                        break;
                    case "other_residents":
                    case "qualification_unknown":
                        exposed -= row.N("qualified");
                        deaths -= row.N("qualified_deaths");
                        break;
                }
                if (deaths == 0) continue;
                string key = DailyCoverageLoss + person + "/";
                bool registered = named == person;
                if (named != null && !registered && row.N("deaths") == 1) continue;
                if (account.Numbers.Remove(ActiveResident + person))
                    account.Numbers[DetailedResidents]--;
                account.Text[ResidentIdentityOutcome + person] = registered ? NamedLoss : deaths == exposed ?
                    "death_by_exhaustive_census" : "residence_unresolved";
                account.Text[ResidentIdentityBasis + person] = Key("resident-vital-outcome", Number(day), account.Id, person);
                account.Text[key + "bucket"] = bucket;
                account.Numbers[key + "day"] = day;
                account.Numbers[key + "exposed"] = exposed;
                account.Numbers[key + "deaths"] = deaths;
                account.Numbers[key + "regional"] = row.N("deaths");
                changed = true;
            }
            if (changed) account.Numbers[CoverageVersion] = checked(account.N(CoverageVersion) + 1);
        }

        private void ArchiveDailyExposure(Account account, Batch batch)
        {
            foreach (var person in AnchoredResidentIdentities(account))
            {
                string key = DailyCoverageLoss + person + "/";
                long day = account.N(key + "day");
                if (day <= batch.CutoffExclusive - 30 || day > batch.CutoffExclusive) continue;
                string bucket = account.S(key + "bucket");
                var receipt = new Fact { Topic = "resident_coverage_outcome", Subject = person,
                    Basis = account.S(ResidentIdentityBasis + person),
                    Text = { ["outcome"] = account.S(ResidentIdentityOutcome + person), ["region"] = account.Id,
                        ["bucket"] = bucket, ["mortality_scope"] = bucket == "" ? "region" : "parent_group" },
                    Numbers = { ["day"] = day, ["pre_death_count"] = account.N(key + "exposed"),
                        ["actual_death_count"] = account.N(key + "deaths"),
                        ["regional_deaths"] = account.N(key + "regional"), ["regional_departures"] = 0 },
                    Refs = { batch.Id, account.S(ResidentCustodyBasis + person), CoverageAnchor(person).S("presence"),
                        Continuity.VitalClock.Event + account.Id + "/" + Number(day) }
                };
                if (receipt.S("outcome")==NamedLoss)
                {
                    var binding=EstateRegistration(account.Id,person);
                    receipt.Text["mortality_scope"]=binding.S("source");
                    receipt.Numbers["slot"]=binding.N("slot");
                    receipt.Numbers["ordinary_ordinal"]=binding.N("ordinary_ordinal");
                }
                if (!batch.Facts.TryGetValue("resident_coverage_outcomes", out var receipts))
                    batch.Facts.Add("resident_coverage_outcomes", receipts = new List<Fact>());
                receipts.Add(receipt);
            }
        }

        private void CloseResidentExposure(WorldState draft,Batch batch)
        {
            var environment=batch.Facts["environment"].ToLookup(f=>f.Subject,StringComparer.Ordinal);
            var outgoing=batch.PostedFlows.Select(id=>draft.FlowPools[id]).Where(p=>p.Kind=="migration" && p.People>0)
                .ToLookup(p=>p.Origin,StringComparer.Ordinal);
            foreach(var entry in batch.Regions)
            {
                string region=entry.Key;
                var account=draft.Accounts[region];
                if (UsesWorldDay) ArchiveDailyExposure(account, batch);
                // A safe merge ends the detailed slot, not the last actual
                // custody proof. Never pick up an opening slot or a pending
                // identity just because a later regional result is known.
                var residents=AnchoredResidentIdentities(account).Where(person=>
                    account.S(ResidentCustodyBasis+person).Length>0 &&
                    account.S(ResidentIdentityOutcome+person).Length==0).ToArray();
                if(residents.Count(person=>account.N(ActiveResident+person)>0)!=account.N(DetailedResidents))
                    throw new InvalidOperationException("Resident coverage differs from its actual current detail set");
                if(residents.Length==0)continue;
                var evidence=environment[region].SingleOrDefault(f=>f.Topic=="resident_mortality_settled");
                var social=environment[region].SingleOrDefault(f=>f.Topic=="region_social_settled");
                // V5 already retired each affected identity on its day.
                // Only departures still need adjudication at this cut.
                long deaths=UsesWorldDay ? 0 : entry.Value.Deaths;
                long exposed=UsesWorldDay ? checked(account.People + outgoing[region].Sum(p => p.People)) :
                    checked(batch.OpeningBalances[region].People+entry.Value.Births);
                if (UsesWorldDay) evidence = null;
                if(evidence!=null && (evidence.N("month",-1)!=batch.Month || evidence.N("day",-1)!=batch.CutoffExclusive ||
                   evidence.N("pre_death_people",-1)!=exposed || evidence.N("actual_deaths",-1)!=deaths ||
                   evidence.N("post_death_people",-1)!=exposed-deaths))
                    throw new InvalidOperationException("Mortality evidence does not match the existing physical census");
                long affectedDetails=0;
                bool changedCoverage=false;
                foreach(var person in residents)
                {
                    string parent=person==account.S(ControlledPlayerPerson)?account.S(ControlledPlayerGroup):"";
                    bool changed=parent=="qualification_unknown" || parent=="other_residents"
                        ?(social?.N("new_qualifications")??0)>0
                        :parent=="other_qualified" && (social?.N("clerical_trained")??0)>0;
                    if(changed)account.Numbers[ResidentParentGroupUnverified+person]=batch.CutoffExclusive;
                    string currentGroup=account.N(ResidentParentGroupUnverified+person)>0?"":parent;
                    var departures=outgoing[region];
                    long left=departures.Sum(p=>p.People);
                    long affected=deaths,leftInGroup=left,cohort=exposed;
                    string mortalityScope="region", bucket="";
                    if(currentGroup.Length>0 && evidence!=null &&
                       entry.Value.ResidentGroups.TryGetValue(currentGroup,out long survivingGroup) &&
                       evidence.Numbers.TryGetValue("pre_death/"+currentGroup,out long pre) &&
                       evidence.Numbers.TryGetValue("deaths/"+currentGroup,out long classDeaths) &&
                       evidence.N("post_death/"+currentGroup,-1)==survivingGroup)
                    {
                        if(pre<1 || classDeaths<0 || classDeaths>pre || pre-classDeaths!=survivingGroup)
                            throw new InvalidOperationException("Mortality group evidence contradicts the one closed census");
                        cohort=pre;
                        affected=classDeaths;
                        leftInGroup=departures.Sum(p=>p.PeopleGroups.TryGetValue(currentGroup,out long people)?people:0);
                        mortalityScope="parent_group";
                        bucket=currentGroup;
                    }
                    if (UsesWorldDay && currentGroup.Length > 0 &&
                        entry.Value.ResidentGroups.TryGetValue(currentGroup, out long alive))
                    {
                        cohort = alive;
                        leftInGroup = departures.Sum(p => p.PeopleGroups.TryGetValue(currentGroup, out long count) ? count : 0);
                        mortalityScope = "parent_group";
                        bucket = currentGroup;
                    }
                    if(affected==0 && leftInGroup==0)continue;
                    // Partial anonymous losses cannot make this person a
                    // proven casualty or an assured resource at this site.
                    string outcome=affected==cohort?"death_by_exhaustive_census":
                        affected+leftInGroup==cohort?"no_longer_present":"residence_unresolved";
                    var basis=Key("resident-coverage-outcome",batch.Id,person);
                    if(account.Numbers.Remove(ActiveResident+person))affectedDetails++;
                    account.Text[ResidentIdentityOutcome+person]=outcome;
                    account.Text[ResidentIdentityBasis+person]=basis;
                    var receipt=new Fact { Topic="resident_coverage_outcome",Subject=person,Basis=basis };
                    receipt.Text["outcome"]=outcome;
                    receipt.Text["region"]=region;
                    receipt.Text["mortality_scope"]=mortalityScope;
                    receipt.Text["bucket"]=bucket;
                    receipt.Numbers["pre_death_count"]=cohort;
                    receipt.Numbers["actual_death_count"]=affected;
                    receipt.Numbers["day"]=batch.CutoffExclusive;
                    receipt.Numbers["regional_deaths"]=deaths;
                    receipt.Numbers["regional_departures"]=left;
                    receipt.Refs.Add(batch.Id);
                    receipt.Refs.Add(account.S(ResidentCustodyBasis+person));
                    receipt.Refs.Add(CoverageAnchor(person).S("presence"));
                    if(evidence?.Basis.Length>0)receipt.Refs.Add(evidence.Basis);
                    receipt.Refs.AddRange(departures.Select(p=>p.Id));
                    if(!batch.Facts.TryGetValue("resident_coverage_outcomes",out var receipts))
                        batch.Facts.Add("resident_coverage_outcomes",receipts=new List<Fact>());
                    receipts.Add(receipt);
                    changedCoverage=true;
                }
                if(!changedCoverage)continue;
                if(affectedDetails>0)account.Numbers[DetailedResidents]-=affectedDetails;
                account.Numbers[CoverageVersion]=checked(account.N(CoverageVersion)+1);
            }
        }

        private void PlanDetailedRations(Account account,int day,long need,long used,
            List<(Account Account,string Person,long Need,long Used)> shares)
        {
            if(account.N(DetailedResidents)==0)return;
            var active=ActiveResidentIdentities(account).ToArray();
            if (active.LongLength!=account.N(DetailedResidents) || active.LongLength>account.People)
                throw new InvalidOperationException("Detailed ration coverage lost its population backing");
            if (active.Length==0) return;
            long people=account.People;
            long offset=(day-1)%people;
            for (int index=0;index<active.Length;index++)
            {
                long place=offset>=people-index ? offset-(people-index) : offset+index;
                long needShare=need/people+(place<need%people?1:0);
                long usedShare=used/people+(place<used%people?1:0);
                shares.Add((account,active[index],needShare,usedShare));
            }
        }
    }
}
