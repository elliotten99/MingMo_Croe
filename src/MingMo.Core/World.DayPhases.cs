using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MingMo.Core
{
    public sealed class WorldDayPhase
    {
        public string Phase="", BaseToken="", ResultToken="";
        public int Day;
    }

    public sealed partial class World
    {
        public const string DailyPhaseCheckpointOption = "daily_phase_checkpoint";

        internal sealed class DayProgress
        {
            public DayProgress() {}
            public WorldDayPhase LastP1, LastP2;
            public SortedDictionary<string,RationPosting> PendingRations;
        }

        internal sealed class DayCheckpoint
        {
            public DayCheckpoint() {}
            public WorldState Completed;
            public DayProgress Progress;
        }

        private DayProgress dayProgress=new DayProgress();
        private bool UsesDailyPhaseCheckpoint =>
            options.Parameters.TryGetValue(DailyPhaseCheckpointOption,out var selected) && selected.N("enabled")==1;

        public int OpenDayPhase => dayProgress.PendingRations==null ? 0 : checked(state.Day+1);

        private int digestedInterventions;
        private string interventionPrefix="", observedInterventions="";

        private string ClosedDayToken() => DayStamp(configHash);
        private string ClosedDayReference() => DayStamp(behaviourKey,true);

        private string DayStamp(string key,bool forDecision=false)
        {
            // Each World owns an append-only committed intervention journal.
            // A restored World rebuilds the prefix on first use.
            while(digestedInterventions<state.Interventions.Count)
            {
                var change=state.Interventions[digestedInterventions];
                interventionPrefix=WorldSave.Digest(interventionPrefix,change);
                // A scheduling experiment belongs to checkpoint identity.
                // It is not an event observable by any participant.
                if(!(change is DistrictReviewChange))
                    observedInterventions=WorldSave.Digest(observedInterventions,change);
                digestedInterventions++;
            }
            string prefix=forDecision ? observedInterventions : interventionPrefix;
            string batch=state.Batches.TryGetValue(state.Month,out var completed)?completed.Id:"";
            if(UsesWorldDay)
                return WorldSave.Digest(key,state.Day,state.Month,batch,prefix,
                    state.Domains[DayFrame].Rows["clock"]);
            return WorldSave.Digest(key,state.Day,state.Month,batch,prefix);
        }

        public string DayPhaseToken() => OpenDayPhase==0 ? ClosedDayToken() : dayProgress.LastP1.ResultToken;

        private void RequireClosedDay()
        {
            if(OpenDayPhase!=0)throw new InvalidOperationException("Finish the committed daily phase before another intervention");
        }

        public WorldDayPhase CommitDayPhase(int day,string phase,string baseToken)
        {
            if(!UsesDailyPhaseCheckpoint)throw new InvalidOperationException("Daily phase checkpoint mode is disabled");
            if(day<1 || (phase!="P1" && phase!="P2") || string.IsNullOrWhiteSpace(baseToken))
                throw new ArgumentException("A known day, phase and exact base token are required");
            if(day%30==0 && !UsesWorldDay)
                throw new InvalidOperationException("The monthly cutoff still commits atomically through AdvanceTo");
            bool first=phase=="P1";
            var previous=first?dayProgress.LastP1:dayProgress.LastP2;
            if(previous!=null && previous.Day==day)
            {
                if(previous.BaseToken!=baseToken)throw new InvalidOperationException("Conflicting daily effect payload");
                return WorldSave.Copy(previous);
            }
            if(day!=(long)state.Day+1 || first==(OpenDayPhase!=0) || baseToken!=DayPhaseToken())
                throw new InvalidOperationException("Wrong phase order or stale daily settlement base");
            var receipt=new WorldDayPhase { Day=day,Phase=phase,BaseToken=baseToken };
            if(first)
            {
                var pending=PrepareHouseholdRations(state.Accounts,day);
                receipt.ResultToken=PrepareDayToken(baseToken,day,pending);
                dayProgress.LastP1=receipt;
                dayProgress.PendingRations=pending;
            }
            else if(UsesWorldDay)
            {
                CompleteWorldDay(day,receipt);
            }
            else
            {
                var correspondence=PrepareDailyArrivalStatusMail(day,state);
                var careEvidence=PrepareHouseholdCareEvidence(day);
                var care=PrepareHouseholdCareClaims(day);
                ApplyHouseholdRations(state.Accounts,dayProgress.PendingRations);
                CommitHouseholdCareEvidence(day,careEvidence);
                CommitHouseholdCareClaims(day,care);
                CommitDailyArrivalStatusMail(state,correspondence);
                state.Day=day;
                dayProgress.PendingRations=null;
                receipt.ResultToken=ClosedDayToken();
                dayProgress.LastP2=receipt;
            }
            return WorldSave.Copy(receipt);
        }

        // Inspection of reserved/committed first-phase computation only. The
        // ordinary account and participant knowledge still read the closed day.
        public Fact ReadOpenDayRation(string region)
        {
            if(OpenDayPhase==0)throw new InvalidOperationException("There is no committed first phase");
            if(!dayProgress.PendingRations.TryGetValue(region,out var account))
                throw new ArgumentException("Unknown resident region",nameof(region));
            var fact=new Fact { Topic="prepared_household_ration",Subject=region,
                Basis=Key("household-ration",Number(OpenDayPhase),region) };
            fact.Numbers["day"]=account.Quantities[RationDay];
            fact.Numbers["need"]=account.Quantities[RationNeed];
            DescribePacing(account.Quantities,fact);
            fact.Numbers["consumed_on_completion"]=account.Quantities[RationUsed];
            if(account.Quantities.TryGetValue(Continuity.GardenClock.Meal,out long garden))
            {
                fact.Numbers["garden_grain_on_completion"]=garden;
                if(garden>0)fact.Refs.Add(Key("garden",region,Number(account.Quantities["garden_meal_lot"])));
            }
            if(account.Quantities.TryGetValue(RationWage,out long wageGrain))
            {
                fact.Numbers["wage_grain_on_completion"]=wageGrain;
                if(wageGrain>0)fact.Refs.Add(account.WageSource);
            }
            return fact;
        }

        private void RestoreDayCheckpoint(DayCheckpoint checkpoint,SortedDictionary<string,Record> choices,string configuration)
        {
            if(!UsesDailyPhaseCheckpoint || checkpoint?.Completed==null || checkpoint.Progress==null ||
               checkpoint.Completed.Day<0 || checkpoint.Completed.Month!=checkpoint.Completed.Day/30 ||
               (UsesEmployment ? !ValidBeneficiaries(checkpoint.Completed,state) :
                   !checkpoint.Completed.Accounts.Keys.SequenceEqual(state.Accounts.Keys)) ||
               !checkpoint.Completed.Domains.Keys.SequenceEqual(state.Domains.Keys))
                throw new InvalidDataException("Malformed completed daily checkpoint");
            state=checkpoint.Completed; dayProgress=checkpoint.Progress;
            if(UsesWorldDay)ValidateWorldDay();
            if(choices!=null)
                throw new InvalidDataException("A legacy month-gated intent cannot be restored as a daily dispatch");
            SelectCorridorAccess(state.Month);
            if(UsesEmployment && OpenDayPhase!=0 &&
                WorldSave.Digest(PrepareHouseholdRations(state.Accounts,OpenDayPhase))!=WorldSave.Digest(dayProgress.PendingRations))
                throw new InvalidDataException("Pending rations, purchases or beneficiary credits differ from closed custody");
            if(dayProgress.LastP2!=null &&
               (dayProgress.LastP2.Phase!="P2" || dayProgress.LastP2.Day<1 || dayProgress.LastP2.Day>state.Day))
                throw new InvalidDataException("Malformed prior daily commit receipt");
            if(OpenDayPhase==0)
            {
                if((dayProgress.LastP1==null)!=(dayProgress.LastP2==null) ||
                   dayProgress.LastP1!=null && (dayProgress.LastP1.Phase!="P1" ||
                    dayProgress.LastP1.Day!=dayProgress.LastP2.Day || dayProgress.LastP1.ResultToken!=dayProgress.LastP2.BaseToken))
                    throw new InvalidDataException("Incompatible completed daily receipt chain");
                return;
            }
            var phase=dayProgress.LastP1;
            if((OpenDayPhase%30==0 && !UsesWorldDay) || phase==null || phase.Phase!="P1" || phase.Day!=OpenDayPhase ||
               !dayProgress.PendingRations.Keys.SequenceEqual(opening.Regions.Keys) ||
               dayProgress.PendingRations.Any(x=>x.Value==null || x.Value.Quantities==null ||
                    !x.Value.Quantities.TryGetValue(RationDay,out var rationDay) || rationDay!=OpenDayPhase ||
                    !ValidPreparedWageRation(x.Key,x.Value)) ||
               phase.BaseToken!=DayStamp(configuration) ||
               phase.ResultToken!=PrepareDayToken(phase.BaseToken,phase.Day,dayProgress.PendingRations))
                throw new InvalidDataException("Malformed pending daily settlement");
        }
        private bool ValidPreparedWageRation(string region,RationPosting posting)
        {
            posting.Quantities.TryGetValue(RationWage,out long intended);
            if(posting.WageHolder=="")return intended==0;
            if(!EarnedLivelihood || posting.WageHolder!=WageHolder(region) ||
               !state.Accounts.TryGetValue(posting.WageHolder,out var holder))return false;
            return posting.WageGrain>=0 && intended>=0 && holder.Grain>=posting.WageGrain &&
                holder.Grain-posting.WageGrain==intended &&
                (intended==0 || (posting.WageSource.Length>0 && posting.WageSource==holder.S(WorkerOwnedGrainBasis)));
        }
    }
}
