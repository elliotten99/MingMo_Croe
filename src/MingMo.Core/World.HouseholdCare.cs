using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Nature;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string HouseholdCareAgreement="controlled_household_care_agreement_v1/";
        private const string HouseholdCareWitness="controlled_household_care_witness_v1/";
        private const string HouseholdCareClaim="controlled_household_care_claim_v1/";
        private const string HouseholdCareLedger="resident_coverage_household_care/";
        private const string HouseholdCareFixture="synthetic_household_care_v1";

        private readonly SortedDictionary<int,List<(string Witness,Record Attestation)>> householdCareEvidence =
            new SortedDictionary<int,List<(string Witness,Record Attestation)>>();

        private readonly SortedDictionary<int,List<(string Claim,Record Order)>> householdCareOrders =
            new SortedDictionary<int,List<(string Claim,Record Order)>>();

        private static bool IsHouseholdCareOption(string key) =>
            key.StartsWith(HouseholdCareAgreement,StringComparison.Ordinal) ||
            key.StartsWith(HouseholdCareWitness,StringComparison.Ordinal) ||
            key.StartsWith(HouseholdCareClaim,StringComparison.Ordinal);

        private static bool ValidHouseholdCareKey(string key) =>
            !string.IsNullOrWhiteSpace(key) && key.Length<=96 && key.IndexOf('/')<0;

        private void ValidateHouseholdCareFixture()
        {
            var entries=options.Parameters.Where(row=>IsHouseholdCareOption(row.Key)).ToArray();
            if(entries.Length==0)return;
            if(!UsesDailyPhaseCheckpoint || entries.Length>48 ||
               entries.Any(row=>row.Value==null || row.Value.S("source")!=HouseholdCareFixture ||
                   !ValidHouseholdCareKey(row.Key.Substring(row.Key.IndexOf('/')+1))))
                throw new ArgumentException("Controlled household care needs bounded inputs and persisted daily phases.");
            foreach(var row in entries.Where(row=>row.Key.StartsWith(HouseholdCareClaim,StringComparison.Ordinal)))
            {
                long day=row.Value.N("day");
                if(day<=30 || day>=int.MaxValue || day%30==0 || !ValidHouseholdCareKey(row.Value.S("case")) || row.Value.S("actor")=="")
                    throw new ArgumentException("A controlled care claim needs an exact day, case and applicant.");
                if(!householdCareOrders.TryGetValue((int)day,out var orders))
                    householdCareOrders.Add((int)day,orders=new List<(string,Record)>());
                orders.Add((row.Key,row.Value));
            }
            foreach(var row in entries.Where(row=>row.Key.StartsWith(HouseholdCareWitness,StringComparison.Ordinal)))
            {
                long day=row.Value.N("reported_day");
                if(day<=30 || day>=int.MaxValue || day%30==0)
                    throw new ArgumentException("Controlled care evidence needs a dated non-monthly delivery.");
                if(!householdCareEvidence.TryGetValue((int)day,out var notices))
                    householdCareEvidence.Add((int)day,notices=new List<(string,Record)>());
                notices.Add((row.Key,row.Value));
            }
        }

        private ResidentPlacement CarePlacement(string person,string household,string region,int serviceDay,
            out string custody,out string merge)
        {
            custody=merge="";
            if(!options.Parameters.TryGetValue(SyntheticResidentCoveragePrefix+person,out var anchor) ||
               anchor.S("household")!=household || anchor.S("region")!=region ||
               !state.Accounts.TryGetValue(region,out var holder) ||
               holder.S(ResidentIdentityOutcome+person)!="")
                return null;
            if(UsesEmployment)
            {
                var placement=CoverageAtService(person,holder,serviceDay,out merge);
                if(placement==null)return null;
                custody=placement.Key;
                return new ResidentPlacement(person,household,region,"",true,placement.Day);
            }
            if(holder.N(ActiveResident+person)<=0)return null;
            custody=holder.S(ResidentCustodyBasis+person);
            return custody==""?null:new ResidentPlacement(person,household,region,"",true,
                checked((int)holder.N(LastResidentChange+person)));
        }

        private List<(string Region,string Archive,string Event)> PrepareHouseholdCareEvidence(int day)
        {
            if(!householdCareEvidence.TryGetValue(day,out var notices))return null;
            var posted=new List<(string,string,string)>();
            foreach(var (witnessKey,witness) in notices)
            {
                string id=witnessKey.Substring(HouseholdCareWitness.Length);
                string grantKey=HouseholdCareAgreement+id;
                if(!options.Parameters.TryGetValue(grantKey,out var grant) || witness.S("agreement")!=grantKey ||
                   witness.S("caregiver")!=grant.S("caregiver") || witness.S("dependent")!=grant.S("dependent") ||
                   witness.S("household")!=grant.S("household") || witness.S("region")!=grant.S("region") ||
                   !state.Accounts.ContainsKey(grant.S("region")) || witness.S("witness")=="" ||
                   witness.S("event")=="" || witness.S("witness")==grant.S("signer") ||
                   grant.S("signer")=="" || witness.N("worker_months")!=1 || grant.N("worker_months")!=1)continue;
                int? source=HouseholdCareFiling.SourceMonth(grant.N("service_month"),day,state.Day,state.Month);
                if(!source.HasValue || !state.Batches.TryGetValue(source.Value,out var batch) ||
                   witness.N("service_day")!=batch.CutoffExclusive)continue;
                posted.Add((grant.S("region"),HouseholdCareLedger+Number(batch.Month)+"/received/"+id,witness.S("event")));
            }
            return posted;
        }

        private void CommitHouseholdCareEvidence(int day,List<(string Region,string Archive,string Event)> evidence)
        {
            if(evidence==null)return;
            foreach(var (region,key,eventId) in evidence)
            {
                var holder=state.Accounts[region];
                holder.Text[key]=eventId;
                holder.Numbers[key+"/day"]=day;
            }
        }

        private sealed class HouseholdCarePosting
        {
            internal string Claim, Case, Region, Person, Dependent, Status, SocialCut, Witness, Event;
            internal string CarerCustody,DependentCustody,CarerMerge,DependentMerge;
            internal int Month;
            internal long WorkerMonths;
        }

        private List<HouseholdCarePosting> PrepareHouseholdCareClaims(int day)
        {
            if(!householdCareOrders.TryGetValue(day,out var orders))return null;
            var postings=new List<HouseholdCarePosting>();
            var settled=new Dictionary<(int Month,string Region),CommittedSociety>();
            var totals=new Dictionary<(int Month,string Region),long>();
            var caregivers=new HashSet<(int Month,string Region,string Person)>();
            var dependents=new HashSet<(int Month,string Region,string Person)>();
            var completedCases=new HashSet<string>(StringComparer.Ordinal);
            var usedEvents=new HashSet<(int Month,string Region,string Event)>();
            foreach(var (claim,order) in orders.OrderBy(order=>order.Claim,StringComparer.Ordinal))
            {
                string id=order.S("case");
                string grantKey=HouseholdCareAgreement+id;
                if(!options.Parameters.TryGetValue(grantKey,out var grant) || order.S("actor")!=grant.S("caregiver") ||
                   !state.Accounts.TryGetValue(grant.S("region"),out var local))continue;
                int? source=HouseholdCareFiling.SourceMonth(grant.N("service_month"),day,state.Day,state.Month);
                if(!source.HasValue || !state.Batches.TryGetValue(source.Value,out var batch))continue;
                var row=new HouseholdCarePosting{Claim=claim,Case=id,Region=local.Id,Person=order.S("actor"),
                    Dependent=grant.S("dependent"),Month=batch.Month,Status="unverified_custody"};
                string root=HouseholdCareLedger+Number(row.Month)+"/";
                if(local.Text.ContainsKey(root+"accepted/"+id) || completedCases.Contains(id))
                {
                    row.Status="already_fulfilled";
                    postings.Add(row);
                    continue;
                }
                postings.Add(row);
                string witnessKey=HouseholdCareWitness+id;
                string received=root+"received/"+id;
                bool proven=options.Parameters.TryGetValue(witnessKey,out var witness) &&
                    local.S(received)!="" && local.S(received)==witness.S("event");
                var filing=HouseholdCareFiling.Read(grant.N("service_month"),batch.CutoffExclusive,
                    grant.N("authorized_day"),grant.N("through_day"),grant.N("revoked_day"),day,state.Day,state.Month,
                    proven?local.N(received+"/day"):0,false);
                if(filing!=HouseholdCareFilingStatus.Ready)
                {
                    row.Status=filing==HouseholdCareFilingStatus.AuthorityUnavailable
                        ?"authority_unavailable":"awaiting_independent_completion";
                    continue;
                }
                string household=grant.S("household"), dependentId=row.Dependent;
                if(household=="" || dependentId=="")continue;
                var caregiver=CarePlacement(row.Person,household,row.Region,batch.CutoffExclusive,
                    out var carerCustody,out row.CarerMerge);
                var dependent=CarePlacement(dependentId,household,row.Region,batch.CutoffExclusive,
                    out var dependentCustody,out row.DependentMerge);
                if(caregiver==null || dependent==null)continue;

                string eventId=local.S(received);
                if(local.Text.ContainsKey(root+"used_witness/"+eventId) || usedEvents.Contains((row.Month,row.Region,eventId)))
                {
                    row.Status="witness_already_used";
                    continue;
                }

                row.Status="ordinary_care_not_proven";
                var pool=(row.Month,row.Region);
                if(!settled.TryGetValue(pool,out var social))
                {
                    var report=batch.Facts["environment"].SingleOrDefault(f=>f.Topic=="region_social_settled" &&
                       f.Subject==row.Region && f.N("month")==batch.Month && f.N("day")==batch.CutoffExclusive);
                    settled.Add(pool,social=report==null?null:
                        CommittedSociety.Read(Key("household-care-social",batch.Id,row.Region),report));
                    totals.Add(pool,local.N(root+"worker_months"));
                }
                if(social==null)continue;
                if(local.N(root+"dependent/"+row.Person)>0 || dependents.Contains((row.Month,row.Region,row.Person)) ||
                   local.N(root+"caregiver/"+dependentId)>0 || caregivers.Contains((row.Month,row.Region,dependentId)))
                {
                    row.Status="conflicting_household_roles";
                    continue;
                }
                long already=local.N(root+"caregiver/"+row.Person)>0 || caregivers.Contains((row.Month,row.Region,row.Person))?1:0;
                row.Status=already>0?"caregiver_work_already_used":"ordinary_care_unavailable";
                if(already!=0 || totals[pool]>=social.OrdinaryCareWorkerMonths)continue;

                Fact Make(string topic,string basis) => new Fact{Topic=topic,Subject=row.Person,Basis=basis,
                    Text={["region"]=row.Region,["household"]=household,["dependent"]=dependentId},
                    Numbers={["worker_months"]=1}};
                var approval=Make(HouseholdCareAttribution.AuthorizedTopic,grantKey);
                approval.Numbers["day"]=grant.N("authorized_day");
                approval.Numbers["through_day"]=grant.N("through_day");
                approval.Refs.AddRange(new[]{carerCustody,dependentCustody});
                var performed=Make(HouseholdCareAttribution.PerformedTopic,witnessKey);
                performed.Numbers["day"]=batch.CutoffExclusive;
                performed.Text["authorization"]=approval.Basis;
                performed.Text["cutoff"]=social.Cutoff;
                performed.Refs.AddRange(new[]{approval.Basis,social.Cutoff});
                var attributed=HouseholdCareAttribution.Read(social,caregiver,dependent,carerCustody,
                    dependentCustody,approval,performed,totals[pool],already);
                if(attributed==null)
                {
                    row.Status="household_assignment_unproven";
                    continue;
                }
                row.Status="fulfilled";
                row.WorkerMonths=attributed.WorkerMonths;
                row.CarerCustody=carerCustody;
                row.DependentCustody=dependentCustody;
                row.SocialCut=attributed.Source;
                row.Witness=attributed.Fulfillment;
                row.Event=eventId;
                totals[pool]=checked(totals[pool]+row.WorkerMonths);
                caregivers.Add((row.Month,row.Region,row.Person));
                dependents.Add((row.Month,row.Region,dependentId));
                completedCases.Add(id);
                usedEvents.Add((row.Month,row.Region,eventId));
            }
            return postings;
        }

        private void CommitHouseholdCareClaims(int day,List<HouseholdCarePosting> postings)
        {
            if(postings==null)return;
            foreach(var row in postings)
            {
                var holder=state.Accounts[row.Region];
                string root=HouseholdCareLedger+Number(row.Month)+"/";
                string key=root+"claim/"+row.Claim.Substring(HouseholdCareClaim.Length);
                holder.Text[key]=row.Status;
                holder.Numbers[key+"/day"]=day;
                if(row.WorkerMonths==0)continue;
                string accepted=root+"accepted/"+row.Case;
                holder.Text[accepted]=row.SocialCut;
                holder.Text[accepted+"/witness"]=row.Witness;
                if(UsesEmployment)
                {
                    holder.Text[accepted+"/carer/custody"]=row.CarerCustody;
                    holder.Text[accepted+"/dependent/custody"]=row.DependentCustody;
                    if(row.CarerMerge!="")holder.Text[accepted+"/carer/merge"]=row.CarerMerge;
                    if(row.DependentMerge!="")holder.Text[accepted+"/dependent/merge"]=row.DependentMerge;
                }
                holder.Text[root+"used_witness/"+row.Event]=row.Case;
                holder.Numbers[accepted+"/day"]=day;
                holder.Numbers[root+"caregiver/"+row.Person]=1;
                holder.Numbers[root+"dependent/"+row.Dependent]=1;
                Add(holder,root+"worker_months",row.WorkerMonths);
            }
        }
    }
}
