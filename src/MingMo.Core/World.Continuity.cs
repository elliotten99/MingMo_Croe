using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        public const string DayFrame="day_frame";
        private bool UsesWorldDay => Game.ReadBaseline(options)==Game.WorldBaseline;
        // Proposals are private until P2. A checkpoint stores the closed world,
        // ration reservations and their joint token; restore re-derives the rest.
        private DomainState reservedDay;

        private void OpenWorldDay()
        {
            // Fail before advancing a misnamed experiment for even one day.
            SoleFoodExposure();
            Continuity.CaseCustody.Validate(options,opening);
            _=UsesIntroductions;
            foreach(var key in options.Parameters.Keys)
            {
                if(key.StartsWith("v5/trade/",StringComparison.Ordinal))
                {
                    var region=key.Substring("v5/trade/".Length);
                    if(!opening.Regions.ContainsKey(region))throw new ArgumentException("Unknown market "+region);
                    TradePolicy(region);
                }
                else if(key.StartsWith(Continuity.TextileLedger.Prefix,StringComparison.Ordinal))
                {
                    var region=key.Substring(Continuity.TextileLedger.Prefix.Length);
                    if(!opening.Regions.ContainsKey(region))throw new ArgumentException("Unknown textile site "+region);
                    Continuity.TextileLedger.Qualified(options,region);
                }
                else if(key.StartsWith("v5/vital/",StringComparison.Ordinal) && key!=SevereRationExposureOption)
                    throw new ArgumentException("Unknown experiment "+key);
            }
            var frame=new DomainState();
            reviews=new Continuity.ReviewCalendar(opening);
            frame.Row("clock").Text["chain"]=behaviourKey;
            foreach(var rid in opening.Regions.Keys)
            {
                var local=frame.Row("local/"+rid);
                local.Numbers["closed_people"]=state.Accounts[rid].People;
                local.Numbers["closing_grain"]=state.Accounts[rid].Grain;
            }
            SocietyRules.OpenCohortDates(opening,state.Domains["environment"]);
            Continuity.RiverReaches.Validate(opening,options);
            OpenExposure();
            OpenWarnings();
            OpenProvision();
            OpenRationPacing();
            OpenSoil(frame);
            mutualEnabled=Continuity.MutualClock.Enabled(options);
            OpenResources(frame);
            OpenSettlements(frame);
            OpenDutyCalendar();
            OpenEstates();
            OpenObligations(frame);
            OpenForeign(frame);
            OpenTender(frame);
            OpenCanals(frame);
            OpenDiet(frame);
            OpenGarden(frame);
            OpenSowing(frame);
            OpenWear(frame);
            state.Domains.Add(DayFrame,frame);
            OpenCarriers(frame);
            OpenDistricts();
            CheckMemberProfiles();
        }

        private string PrepareDayToken(string token,int day,SortedDictionary<string,RationPosting> food)
        {
            if(!UsesWorldDay)return WorldSave.Digest(token,day,food);
            if(atlas==null)return PlanWorldDay(token,day,food);
            try
            {
                BeginCalls(day,state);
                return PlanWorldDay(token,day,food);
            }
            finally { calls=null; }
        }

        private string PlanWorldDay(string token,int day,SortedDictionary<string,RationPosting> food)
        {
            var prior=state.Domains[DayFrame];
            var plan=new DomainState();
            if(atlas!=null)ResumeCharters(day,prior,plan);
            foreach(string rid in opening.Regions.Keys)
            {
                var original=prior.Rows["local/"+rid];
                var local=plan.Row("local/"+rid);
                var q=food[rid].Quantities;
                var account=state.Accounts[rid];
                local.Numbers["day"]=day;
                local.Numbers["opened_people"]=account.People;
                local.Numbers["opening_grain"]=account.Grain;
                local.Numbers["need"]=q[RationNeed];
                local.Numbers["eaten"]=q[RationUsed];
                DescribePacing(q,local);
                local.Numbers["grain_after_ration"]=food[rid].Grain;
                if(q.TryGetValue(AidStock,out long relief))local.Numbers["relief_after_ration"]=relief;
                if(gardenSites.Contains(rid))
                    local.Numbers["garden_after_ration"]=q[Continuity.GardenClock.Stock];
                ProjectMealHorizon(day,rid,account.People,local,q[Remainder]);
                local.Numbers["review_day"]=original.N("review_day");
                local.Numbers["general_day"]=original.N("general_day");
                ForecastReview(state,rid,plan);
                bool first=original.N("review_day")==day-1;
                local.Numbers["window_need"]=checked((first?0:original.N("window_need"))+q[RationNeed]);
                local.Numbers["window_gap"]=checked((first?0:original.N("window_gap"))+q[RationNeed]-q[RationUsed]);
                local.Numbers["review_requirement"]=original.N("review_requirement");
                local.Numbers["reserve"]=original.N("reserve");
                local.Text["response"]=original.S("response","routine");
            }
            PlanExposureDay(day,state,plan);
            var natural=Continuity.WaterClock.Plan(day,opening,options,state,plan);
            Continuity.HouseholdClock.Plan(day,opening,options,state,plan);
            PlanVitalDay(day,state,plan);
            PlanWear(day,state,plan);
            if(atlas!=null)CarryMembers(prior,plan);
            CarryPurchases(prior,plan);
            PlanDailyCustody(day,state,plan);
            PlanAdministrationDay(day,state,plan);
            PlanFreightDay(day,state,plan);
            if(atlas!=null && !FixCalls(plan))return PlanWorldDay(token,day,food);
            PlanPassageFood(day,state,plan);
            PlanProjectDay(day,state,plan);
            PlanTreatmentDay(day,state,plan);
            PlanDutyDay(day,state,plan);
            PlanAppointmentDay(day,state,plan);
            PlanCompactDay(day,state,plan);
            PlanJusticeDay(day,state,plan);
            PlanIntroductions(day,state,plan);
            PlanTeachingDay(day,state,plan);
            PlanKinDay(day,state,plan);
            PlanDietDay(day,state,plan,food);
            PlanMutualDay(day,state,plan);
            PlanLandingWork(day,state,plan);
            PlanCarriers(day,state,plan);
            PlanTenderDay(day,state,plan);
            PlanSettlementDay(day,state,plan);
            PlanWarningDay(day,state,plan);
            PlanHouseholdMonth(day,state,plan);
            PlanResources(day,state,plan);
            foreach(string id in gardenSites)PlanGarden(day,id,state,plan,food[id]);
            PlanProductionDay(day,state,plan);
            PlanSowing(day,state,plan);
            PlanSoilDay(day,state,plan);
            PlanPostDay(day,state,plan);
            // Bind the changed physical ledgers and each dispatched flow.
            // Older harvest and population histories are immutable here.
            var water=natural.Rows.Where(x=>x.Key.StartsWith("daily_",StringComparison.Ordinal) || x.Key=="water_totals")
                .ToDictionary(x=>x.Key,x=>x.Value,StringComparer.Ordinal);
            var schedule=ScheduleDay(day,state,plan,natural);
            var receipt=WorldSave.Digest(token,day,food,plan,schedule,reservedRoadRoom,new SortedDictionary<string,Record>(water,StringComparer.Ordinal));
            reservedDay=plan;
            return receipt;
        }

        private void CompleteWorldDay(int day,WorldDayPhase receipt)
        {
            if(reservedDay==null)throw new InvalidOperationException("There is no binding daily reservation");
            var prior=state;
            var prepared=reservedDay;
            var closed=LatestClose;
            bool boundary=day%30==0;
            try
            {
                state=closed;
                var evidence=PrepareHouseholdCareEvidence(day);
                var care=PrepareHouseholdCareClaims(day);
                var mail=boundary?null:PrepareDailyArrivalStatusMail(day,closed);
                state=prior.ForDay();
                RunChanges(secondInDay,SecondsPerDay);
                if(!boundary)
                {
                    if(mail!=null)
                    {
                        // An office review may have no correspondence. Freight
                        // and post detach separately on their first actual write.
                        if(mail.Mail?.Count>0)
                        {
                            state.SignalPools=Table(state.SignalPools);
                            if(mail.Mail.Any(note=>note.Status=="received"))state.Known=Table(state.Known);
                        }
                        state.Domains["public"]=new DomainState {Rows=Table(state.Domains["public"].Rows)};
                    }
                    CommitDailyArrivalStatusMail(state,mail);
                }
                CommitHouseholdCareEvidence(day,evidence);
                CommitHouseholdCareClaims(day,care);
                ApplyVitalDay(day,closed,reservedDay);
                if(estateBindings.Count>0)ApplyEstateTitle(day,closed,LandTenure.Warrant);
                ApplyTeachingDay(day,closed,reservedDay);
                ApplyKinDay(day,reservedDay);
                reservedDay=DispatchGranaryDay(day,reservedDay);
                reservedDay=DispatchContracts(day,reservedDay);
                if(boundary)CommitMonth(state.Month+1,day,closed);
                else state.Day=day;

                var frame=CloseWorldDay(closed,day);
                state.Domains[DayFrame]=frame;
                if(boundary)CloseDistricts(state.Batches[state.Month]);
                receipt.ResultToken=ClosedDayToken();
                dayProgress.LastP2=receipt;
                dayProgress.PendingRations=null;
                reservedDay=null;
                ClearClock();
                reservedRoadRoom=null;
            }
            catch
            {
                state=prior;
                reservedDay=prepared;
                SelectCorridorAccess(closed.Month);
                throw;
            }
        }

        private DomainState CloseWorldDay(WorldState closed,int day)
        {
            var frame=WorldSave.Copy(reservedDay);
            ApplyFreightDay(day,closed,frame);
            DeliverContracts(day,frame);
            if(estateBindings.Count>0)CloseEstates(day,closed,frame);
            DeliverDutyDay(day,frame);
            SyncVitalMovements(day,frame);
            ClosePassageFood(day,frame);
            SyncTeachingDay(day,frame);
            SyncKinDay(day,frame);
            CloseMutualDay(day,frame);
            ApplyPostDay(day,closed,frame);
            CloseCompactDay(day,closed,frame);
            DeliverObligations(frame,day);
            DeliverCanals(day,frame);
            DeliverProjects(day,frame);
            DeliverTradeDay(day,frame);
            DeliverForeign(day,frame);
            DeliverGranaryDay(day,frame);
            ReadReliefBalances(frame);
            DeliverProductionDay(day,frame);
            DeliverResources(day,frame);
            CloseDietDay(day,frame);
            CloseGarden(day,frame);
            CloseSowing(day,frame);
            ValidateGarden(frame);
            ValidateSowing(frame);
            DeliverSoilDay(day,frame);
            CloseAdministration(day,frame);
            CloseAppointments(day,frame);
            CloseJustice(day,frame);
            CloseSettlementDay(day,frame);
            SyncHealthDay(day,closed,frame);
            DispatchWarnings(day,frame);
            SyncTreatmentDay(closed,frame);
            CloseWear(day,frame);
            CloseCarriers(day,frame);
            CloseOutstations(day,closed,frame);
            var last=closed.Domains[DayFrame].Rows["clock"];
            var clock=frame.Row("clock");
            clock.Numbers["day"]=day;
            foreach(string rid in opening.Regions.Keys)
            {
                var row=frame.Rows["local/"+rid];
                var a=state.Accounts[rid];
                row.Numbers["closed_people"]=a.People;
                row.Numbers["closing_grain"]=a.Grain;
                if(a.N(RationDay)!=day || row.N("need")!=a.N(RationNeed) || row.N("eaten")!=a.N(RationUsed))
                    throw new InvalidOperationException("Actual household debit differs from P1");
                var prior=closed.Domains[DayFrame].Rows["local/"+rid];
                long Window(string key,long value)=>checked((prior.N("review_day")==day-1?0:prior.N(key))+value);
                row.Numbers["window_dry"]=Window("window_dry",row.N("water_shortfall"));
                row.Numbers["window_care"]=Window("window_care",row.N("house_care_gap"));
                row.Numbers["window_public"]=Window("window_public",row.N("public_today")+row.N("canal_today"));
            }
            CloseReviews(day,closed,frame);
            CloseHouseholdReviews(day,closed,frame);
            clock.Text["chain"]=WorldSave.Digest(last.S("chain"),day,frame);
            return frame;
        }

        private void ValidateWorldDay()
        {
            if(!state.Domains.TryGetValue(DayFrame,out var frame) || !frame.Rows.TryGetValue("clock",out var clock) ||
                clock.N("day")!=state.Day || clock.S("chain").Length!=64 ||
                (state.Day>0 && dayProgress.LastP2?.Day!=state.Day) ||
                (state.Day==0 && dayProgress.LastP2!=null))
                throw new InvalidDataException("Invalid day review clock");
            Continuity.RiverReaches.Pending(opening,state.Domains["environment"],state.Day);
            ValidateReviews(frame);
            ValidateSoil(frame);
            ValidateResources(frame);
            ValidateDiet(frame);
            ValidateGarden(frame);
            ValidateSowing(frame);
            ValidateObligations(frame);
            ValidateOutstations(frame);
            ValidateForeign(frame);
            ValidateTender(frame);
            ValidatePlaceCustody(state);
            ValidateFreight(frame);
            ValidatePassageFood(frame);
            ValidateContracts(frame);
            ValidateEstates(frame);
            ValidateGranary(frame);
            ValidateRelief();
            ValidateDutyDay(frame);
            ValidateVitalDay(frame);
            ValidateTeachingDay(frame);
            ValidateKinDay(frame);
            ValidateMutual(frame);
            ValidateSettlements(frame);
            ValidateWarnings(frame);
            ValidateCanals(frame);
            ValidateTreatmentDay(frame);
            ValidateHealthDay(frame);
            ValidateProjects(frame);
            ValidateAdministration(frame);
            ValidateAppointments(frame);
            ValidateCompact(frame);
            ValidateJustice(frame);
            ValidateIntroductions(frame);
            foreach(string rid in opening.Regions.Keys)
                if(!frame.Rows.TryGetValue("local/"+rid,out var local) ||
                   local.N("day")!=state.Day || local.N("closed_people")!=state.Accounts[rid].People ||
                   local.N("closing_grain")!=state.Accounts[rid].Grain)
                    throw new InvalidDataException("Invalid regional day receipt");
        }
    }
}
