using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace MingMo.Core
{
    public sealed class SocietyProfile
    {
        public int DependentShareBp { get; set; }
        public int MaturityMonths { get; set; } = 216;
        public int CareNeedBp { get; set; }
        public long CareSlots { get; set; }
        public long MedicineCareSlots { get; set; }
        public int CareLaborPerSlot { get; set; } = 1;
        public long QualifiedServiceSlots { get; set; }
        public long TrainingSlots { get; set; }
        public int TrainingMonths { get; set; } = 3;
        public int StudentsPerTeacher { get; set; } = 4;
        public int InitialQualifiedBp { get; set; }
        public int QualifiedYieldBonusBp { get; set; }
        public string CustomPriority { get; set; } = "care_first";
    }
    public sealed class DependentCohort
    {
        public string Id { get; set; } = "";
        public string AgeBasis { get; set; } = "";
        public long Count { get; set; }
        public int OriginMonth { get; set; }
        public int DueMonth { get; set; }
        public DependentCohort Copy() { return (DependentCohort)MemberwiseClone(); }
    }
    public sealed class TrainingCohort
    {
        public string Id { get; set; } = "";
        public long Count { get; set; }
        public int StartedMonth { get; set; }
        public int Remaining { get; set; }
        public TrainingCohort Copy() { return (TrainingCohort)MemberwiseClone(); }
    }
    public sealed class PendingQualification
    {
        public string Id { get; set; } = "";
        public long Count { get; set; }
        public int CompletedMonth { get; set; }
        public int DueMonth { get; set; }
        public PendingQualification Copy() { return (PendingQualification)MemberwiseClone(); }
    }
    public sealed class SocietyAudit
    {
        public long People { get; set; }
        public long Dependents { get; set; }
        public long WorkingAge { get; set; }
        public long Births { get; set; }
        public long Deaths { get; set; }
        public long MigrationIn { get; set; }
        public long MigrationOut { get; set; }
        public long Matured { get; set; }
        public long PopulationExits { get; set; }
        public long IdentityWithdrawals { get; set; }
        public long LostQualifications { get; set; }
        public long LostTraining { get; set; }
        public long Qualified { get; set; }
        public long NewQualifications { get; set; }
        public long CareNeed { get; set; }
        public long CareCompleted { get; set; }
        public long ExternalCareCompleted { get; set; }
        public long MedicineUsed { get; set; }
        public long MedicineCareWorkers { get; set; }
        public long HouseholdUnits { get; set; }
        public long NewHouseholds { get; set; }
        public long HouseholdFormationWorkers { get; set; }
        public long UnpairedAdults { get; set; }
        public long TrainingPostponed { get; set; }
        public long CareWorkers { get; set; }
        public long CareWaiting { get; set; }
        public long Students { get; set; }
        public long Teachers { get; set; }
        public long Enrolled { get; set; }
        public long TrainingCompleted { get; set; }
        public long ProductiveWorkers { get; set; }
        public long ProductiveUnits { get; set; }
        public long QualifiedProductive { get; set; }
        public long QualifiedServiceWorkers { get; set; }
        public long ServiceLaborRequested { get; set; }
        public long ServiceWorkers { get; set; }
        public long PublicLaborRequested { get; set; }
        public long PublicLaborUsed { get; set; }
        public long HouseholdFoodNeed { get; set; }
        public string CustomPriority { get; set; } = "";
        public SocietyAudit Copy() { return (SocietyAudit)MemberwiseClone(); }
        public Dictionary<string, long> Values() { return new Dictionary<string, long>(EnvironmentRules.Scalars(this).Numbers, StringComparer.Ordinal); }
    }
    public sealed class SocietyState
    {
        public long ObservedPeople { get; set; }
        public long SeenBirths { get; set; }
        public long SeenDeaths { get; set; }
        public long SeenMigrationIn { get; set; }
        public long SeenMigrationOut { get; set; }
        public long Dependents { get; set; }
        public long Qualified { get; set; }
        public long HouseholdUnits { get; set; }
        public long PendingAdults { get; set; }
        public long CareWaiting { get; set; }
        public long CareRemainder { get; set; }
        public int LastMonth { get; set; }
        public List<DependentCohort> DependentCohorts { get; set; } = new List<DependentCohort>();
        public List<TrainingCohort> Training { get; set; } = new List<TrainingCohort>();
        public List<PendingQualification> PendingQualifications { get; set; } = new List<PendingQualification>();
        public Dictionary<string, SocietyAudit> Ledger { get; set; } = new Dictionary<string, SocietyAudit>(StringComparer.Ordinal);
        public SocietyState Copy()
        {
            var x = (SocietyState)MemberwiseClone(); x.DependentCohorts = DependentCohorts.Select(c => c.Copy()).ToList(); x.Training = Training.Select(c => c.Copy()).ToList();
            x.PendingQualifications = PendingQualifications.Select(c => c.Copy()).ToList();
            x.Ledger = Ledger.ToDictionary(p => p.Key, p => p.Value.Copy(), StringComparer.Ordinal); return x;
        }
    }
    public sealed class SocietyPlan
    {
        public SocietyState State { get; set; } = new SocietyState();
        public SocietyAudit Audit { get; set; } = new SocietyAudit();
        public long ProductiveWorkers { get; set; }
        public long ProductiveUnits { get; set; }
        public long ReferenceWorkers { get; set; }
        public long MedicineUsed { get; set; }
        public long ServiceWorkers { get; set; }
        public long QualifiedWorkers { get; set; }
        public long QualifiedServiceWorkers { get; set; }
    }
    public static class SocietyRules
    {
        private const long Bp = 10000;
        private static void Require(bool condition, string text) { if (!condition) throw new ArgumentException(text); }
        private static long Ratio(long amount, long numerator, long denominator)
        { long rem; return EnvironmentRules.Quotient((BigInteger)amount*numerator, Math.Max(1, denominator), out rem); }
        public static void ValidateProfile(SocietyProfile p)
        {
            Require(p != null, "Missing social profile");
            foreach (int n in new[] { p.DependentShareBp, p.CareNeedBp, p.InitialQualifiedBp, p.QualifiedYieldBonusBp }) Require(n >= 0 && n <= Bp, "Invalid social basis points");
            Require(p.CareSlots >= 0 && p.MedicineCareSlots >= 0 && p.QualifiedServiceSlots >= 0 && p.TrainingSlots >= 0 && p.CareLaborPerSlot > 0 && p.MaturityMonths > 0 && p.MaturityMonths <= 1200 && p.TrainingMonths > 0 && p.StudentsPerTeacher > 0, "Services require finite labour and duration");
            Require(p.CustomPriority == "care_first" || p.CustomPriority == "training_first", "Unknown synthetic social priority");
        }
        public static string ProfileKey(SocietyProfile p)
        {
            ValidateProfile(p); return string.Join("/", new[] { p.DependentShareBp.ToString(CultureInfo.InvariantCulture), p.MaturityMonths.ToString(CultureInfo.InvariantCulture), p.CareNeedBp.ToString(CultureInfo.InvariantCulture), p.CareSlots.ToString(CultureInfo.InvariantCulture), p.MedicineCareSlots.ToString(CultureInfo.InvariantCulture), p.CareLaborPerSlot.ToString(CultureInfo.InvariantCulture), p.TrainingSlots.ToString(CultureInfo.InvariantCulture), p.QualifiedServiceSlots.ToString(CultureInfo.InvariantCulture), p.TrainingMonths.ToString(CultureInfo.InvariantCulture), p.StudentsPerTeacher.ToString(CultureInfo.InvariantCulture), p.InitialQualifiedBp.ToString(CultureInfo.InvariantCulture), p.QualifiedYieldBonusBp.ToString(CultureInfo.InvariantCulture), p.CustomPriority });
        }
        public static SocietyState InitialState(long people, SocietyProfile profile)
        {
            ValidateProfile(profile); Require(people >= 0, "Negative residents");
            long dependents = Ratio(people, profile.DependentShareBp, Bp);
            var state = new SocietyState { HouseholdUnits = people==0?0:(people+3)/4, ObservedPeople = people, Dependents = dependents, Qualified = Ratio(people-dependents, profile.InitialQualifiedBp, Bp) };
            // Uniform synthetic opening ages, represented exactly by CDF differences.
            // No historical birth dates are asserted and no residents are created.
            for (int due = 1; due <= profile.MaturityMonths; ++due)
            {
                long count = Ratio(dependents,due,profile.MaturityMonths)-Ratio(dependents,due-1,profile.MaturityMonths);
                if (count > 0) state.DependentCohorts.Add(new DependentCohort { Id = "opening/"+due.ToString(CultureInfo.InvariantCulture), Count = count, OriginMonth = 0, DueMonth = due, AgeBasis = "synthetic_uniform_opening" });
            }
            return state;
        }
        public static void ValidateState(SocietyState state)
        {
            Require(state != null && state.DependentCohorts != null && state.Training != null && state.PendingQualifications != null && state.Ledger != null, "Missing social state");
            foreach (long n in new[] { state.ObservedPeople, state.SeenBirths, state.SeenDeaths, state.SeenMigrationIn, state.SeenMigrationOut, state.Dependents, state.Qualified, state.CareWaiting, state.CareRemainder, state.LastMonth, state.HouseholdUnits, state.PendingAdults }) Require(n >= 0, "Negative social subset");
            Require(state.Dependents+state.Qualified <= state.ObservedPeople && state.CareRemainder < Bp && state.HouseholdUnits <= state.ObservedPeople && state.PendingAdults <= state.ObservedPeople-state.Dependents, "Invalid resident subset");
            var ids = new HashSet<string>(StringComparer.Ordinal); long trainees = 0;
            foreach (var c in state.DependentCohorts)
                Require(c != null && !string.IsNullOrWhiteSpace(c.Id) && ids.Add("age/"+c.Id) && c.Count > 0 && c.OriginMonth >= 0 && c.OriginMonth <= state.LastMonth && c.DueMonth > state.LastMonth &&
                    (c.AgeBasis == "synthetic_uniform_opening" || c.AgeBasis == "observed_birth" || c.AgeBasis == "unknown_arrival_conservative_wait"),"Invalid dependent age provenance");
            Require(state.DependentCohorts.Sum(c => c.Count) == state.Dependents,"Age cohorts do not match the resident dependent subset");
            foreach (var c in state.Training) { Require(c != null && !string.IsNullOrWhiteSpace(c.Id) && ids.Add(c.Id) && c.Count > 0 && c.Remaining > 0 && c.StartedMonth > 0 && c.StartedMonth <= state.LastMonth, "Invalid training cohort"); trainees = checked(trainees+c.Count); }
            foreach (var c in state.PendingQualifications) { Require(c != null && !string.IsNullOrWhiteSpace(c.Id) && ids.Add(c.Id) && c.Count > 0 && c.CompletedMonth > 0 && c.CompletedMonth <= state.LastMonth && c.DueMonth == c.CompletedMonth+1 && c.DueMonth > state.LastMonth, "Qualification must wait for next period"); trainees = checked(trainees+c.Count); }
            Require(state.Dependents+state.Qualified+trainees <= state.ObservedPeople, "Training cloned residents");
        }
        private sealed class ExitPart
        {
            public string Key = ""; public long Count, Loss, Remainder; public Action<long> Apply = n => { };
        }
        private static List<ExitPart> ApplyExits(SocietyState state,long population,long exits)
        {
            var parts = new List<ExitPart>();
            foreach (var c in state.DependentCohorts) parts.Add(new ExitPart {Key="dependent/"+c.Id,Count=c.Count,Apply=n=>c.Count-=n});
            parts.Add(new ExitPart {Key="qualified",Count=state.Qualified,Apply=n=>state.Qualified-=n});
            foreach (var c in state.Training) parts.Add(new ExitPart {Key="training/"+c.Id,Count=c.Count,Apply=n=>c.Count-=n});
            foreach (var c in state.PendingQualifications) parts.Add(new ExitPart {Key="pending/"+c.Id,Count=c.Count,Apply=n=>c.Count-=n});
            long classified=parts.Sum(p=>p.Count); Require(classified<=population && exits>=0 && exits<=population,"Resident exits exceed the source population");
            parts.Add(new ExitPart {Key="unclassified_adult",Count=population-classified});
            long left=exits;
            foreach(var p in parts) { p.Loss=population==0?0:EnvironmentRules.Quotient((BigInteger)p.Count*exits,population,out p.Remainder);left-=p.Loss; }
            foreach(var p in parts.OrderByDescending(p=>p.Remainder).ThenBy(p=>p.Key,StringComparer.Ordinal)) if(left>0 && p.Loss<p.Count) { ++p.Loss;--left; }
            Require(left==0,"Cannot apportion actual resident exits"); foreach(var p in parts)p.Apply(p.Loss);return parts;
        }
        private static long OverlappingWithdrawal(long count,long exits,long population)
        { long rem;return population==0?0:Math.Min(count,EnvironmentRules.Quotient((BigInteger)count*exits,population,out rem)); }
        public static SocietyPlan PlanMonth(string region, int month, RegionEnvironmentDefinition config,
            SocietyState state, PopulationSnapshot account, long hungerWorkers, long externalCare=0, long frailtyBp=0, bool trainingAllowed=true, bool formationAllowed=false)
        {
            var p = config.Society; ValidateProfile(p); ValidateState(state);
            Require(month == state.LastMonth+1 && hungerWorkers >= 0 && account != null, "Social month is not consecutive");
            var s = state.Copy(); long people = account.People;
            long births = account.Births-s.SeenBirths, deaths = account.Deaths-s.SeenDeaths, incoming = account.MigrationIn-s.SeenMigrationIn, outgoing = account.MigrationOut-s.SeenMigrationOut;
            Require(people >= 0 && births >= 0 && deaths >= 0 && incoming >= 0 && outgoing >= 0 && (BigInteger)s.ObservedPeople+births-deaths+incoming-outgoing == people, "Resident change lacks real demographic flow");
            long preExitPeople=checked(s.ObservedPeople+births+incoming), exits=checked(deaths+outgoing);
            if(births>0) s.DependentCohorts.Add(new DependentCohort {Id="birth/"+(month-1).ToString(CultureInfo.InvariantCulture),Count=births,OriginMonth=month-1,DueMonth=checked(month-1+p.MaturityMonths),AgeBasis="observed_birth"});
            long incomingDependents=Ratio(incoming,p.DependentShareBp,Bp);
            if(incomingDependents>0) s.DependentCohorts.Add(new DependentCohort {Id="arrival/"+month.ToString(CultureInfo.InvariantCulture),Count=incomingDependents,OriginMonth=month,DueMonth=checked(month+p.MaturityMonths),AgeBasis="unknown_arrival_conservative_wait"});
            var exitParts=ApplyExits(s,preExitPeople,exits);
            long qualificationLoss=exitParts.Where(x=>x.Key=="qualified").Sum(x=>x.Loss), trainingLoss=exitParts.Where(x=>x.Key.StartsWith("training/",StringComparison.Ordinal)||x.Key.StartsWith("pending/",StringComparison.Ordinal)).Sum(x=>x.Loss);
            long identityWithdrawals=exitParts.Where(x=>x.Key!="unclassified_adult").Sum(x=>x.Loss);
            s.CareWaiting-=OverlappingWithdrawal(s.CareWaiting,exits,preExitPeople);
            long matured=s.DependentCohorts.Where(c=>c.DueMonth<=month).Sum(c=>c.Count);
            s.DependentCohorts=s.DependentCohorts.Where(c=>c.Count>0&&c.DueMonth>month).OrderBy(c=>c.DueMonth).ThenBy(c=>c.Id,StringComparer.Ordinal).ToList();
            s.Dependents=s.DependentCohorts.Sum(c=>c.Count);
            s.PendingAdults=Math.Max(0,s.PendingAdults-OverlappingWithdrawal(s.PendingAdults,exits,preExitPeople))+matured;
            s.HouseholdUnits=Math.Min(people,Math.Max(0,s.HouseholdUnits-OverlappingWithdrawal(s.HouseholdUnits,exits,preExitPeople)));
            long adults = people-s.Dependents;s.PendingAdults=Math.Min(adults,s.PendingAdults); s.Qualified = Math.Min(s.Qualified, adults); long remaining = adults-s.Qualified;
            foreach (var c in s.PendingQualifications) { c.Count = Math.Min(remaining, c.Count); remaining -= c.Count; }
            foreach (var c in s.Training) { c.Count = Math.Min(remaining, c.Count); remaining -= c.Count; }
            long newQualifications = s.PendingQualifications.Where(c => c.DueMonth <= month).Sum(c => c.Count); s.Qualified += newQualifications;
            s.PendingQualifications = s.PendingQualifications.Where(c => c.DueMonth > month && c.Count > 0).ToList();
            s.Training = s.Training.Where(c => c.Count > 0).ToList();
            Require(externalCare>=0&&frailtyBp>=0&&frailtyBp<=Bp,"Invalid completed care or pressure");
            long externalCompleted=Math.Min(s.CareWaiting,externalCare);s.CareWaiting-=externalCompleted;
            long rem; long incident = EnvironmentRules.Quotient((BigInteger)adults*p.CareNeedBp+s.CareRemainder, Bp, out rem); s.CareRemainder = rem;
            long patients = Math.Min(adults, Math.Max(checked(s.CareWaiting+incident),Ratio(adults,frailtyBp,Bp)));
            long healthy = Math.Max(0, Ratio(adults, Math.Min(people, hungerWorkers), Math.Max(1, people))-patients);
            long qualifiedHealthy = Ratio(s.Qualified, healthy, Math.Max(1, adults));
            Require(account.PublicLaborDue >= 0&&account.ServiceLaborDue>=0, "Negative paid service or public work");
            // A paid finite service period receives its requested shift first;
            // routine public work can only use the remaining healthy people.
            long serviceWorkers=Math.Min(healthy,account.ServiceLaborDue);
            long publicWorkers = Math.Min(healthy-serviceWorkers, account.PublicLaborDue), pool = healthy-serviceWorkers-publicWorkers;
            long qualifiedPool = Ratio(qualifiedHealthy, pool, Math.Max(1, healthy)), unqualifiedPool = pool-qualifiedPool;
            long careDone = 0, careWorkers = 0, students = 0, teachers = 0, medicineUsed = 0, medicineCareWorkers = 0;
            long active = s.Training.Sum(c => c.Count), pending = s.PendingQualifications.Sum(c => c.Count);
            long newCandidates=trainingAllowed?Math.Max(0,adults-s.Qualified-active-pending):0;
            long candidates = Math.Min(p.TrainingSlots, checked(active+newCandidates));
            Action care = () => {
                careDone = Math.Min(patients, Math.Min(p.CareSlots, pool/p.CareLaborPerSlot)); careWorkers = checked(careDone*p.CareLaborPerSlot);
                medicineUsed=Math.Min(Math.Min(careDone,p.MedicineCareSlots),Math.Min(account.CareMedicine,qualifiedPool/p.CareLaborPerSlot));
                medicineCareWorkers=checked(medicineUsed*p.CareLaborPerSlot);qualifiedPool-=medicineCareWorkers;
                long ordinaryCare=careWorkers-medicineCareWorkers;
                qualifiedPool -= Math.Max(0, ordinaryCare-unqualifiedPool); unqualifiedPool = Math.Max(0, unqualifiedPool-ordinaryCare); pool -= careWorkers;
            };
            Action teach = () => {
                students = Math.Min(candidates, Math.Min(unqualifiedPool, Math.Min(checked(qualifiedPool*p.StudentsPerTeacher), Ratio(pool, p.StudentsPerTeacher, p.StudentsPerTeacher+1L))));
                teachers = (students+p.StudentsPerTeacher-1)/p.StudentsPerTeacher;
                qualifiedPool -= teachers; unqualifiedPool -= students; pool -= students+teachers;
            };
            if (p.CustomPriority == "care_first") { care(); teach(); } else { teach(); care(); }
            long servedLeft = students; var updated = new List<TrainingCohort>(); var completed = new List<PendingQualification>();
            foreach (var c in s.Training.OrderBy(c=>c.StartedMonth).ThenBy(c=>c.Id,StringComparer.Ordinal))
            {
                long served = Math.Min(servedLeft, c.Count); servedLeft -= served;
                if (c.Count > served) updated.Add(new TrainingCohort { Id = c.Id, Count = c.Count-served, StartedMonth = c.StartedMonth, Remaining = c.Remaining });
                if (served > 0)
                {
                    var treated = new TrainingCohort { Id = c.Id+"/service"+month.ToString(CultureInfo.InvariantCulture), Count = served, StartedMonth = c.StartedMonth, Remaining = c.Remaining-1 };
                    if (treated.Remaining == 0) completed.Add(new PendingQualification { Id = treated.Id, Count = served, CompletedMonth = month, DueMonth = month+1 }); else updated.Add(treated);
                }
            }
            long enrolled = servedLeft;
            if (enrolled > 0)
            {
                var c = new TrainingCohort { Id = region+"/apprentices/"+month.ToString(CultureInfo.InvariantCulture), Count = enrolled, StartedMonth = month, Remaining = p.TrainingMonths-1 };
                if (c.Remaining == 0) completed.Add(new PendingQualification { Id = c.Id, Count = c.Count, CompletedMonth = month, DueMonth = month+1 }); else updated.Add(c);
            }
            s.Training = updated.OrderBy(c=>c.StartedMonth).ThenBy(c=>c.Id,StringComparer.Ordinal).ToList(); s.PendingQualifications.AddRange(completed);
            s.PendingQualifications=s.PendingQualifications.OrderBy(c=>c.DueMonth).ThenBy(c=>c.Id,StringComparer.Ordinal).ToList(); s.CareWaiting = patients-careDone;
            // Qualified administration has an explicit finite office roster.
            // These worker-months cannot also be used for crops, care or teaching.
            long qualifiedService = Math.Min(p.QualifiedServiceSlots, qualifiedPool);
            qualifiedPool -= qualifiedService; pool -= qualifiedService;
            long newHouseholds=formationAllowed?Math.Min(Math.Min(s.PendingAdults,pool)/2,Math.Max(0,people-s.HouseholdUnits)):0;
            long householdWorkers=checked(newHouseholds*2);s.PendingAdults-=householdWorkers;s.HouseholdUnits+=newHouseholds;qualifiedPool-=Math.Max(0,householdWorkers-unqualifiedPool);unqualifiedPool=Math.Max(0,unqualifiedPool-householdWorkers);pool-=householdWorkers;
            long units = checked(pool+Ratio(qualifiedPool, p.QualifiedYieldBonusBp, Bp));
            var audit = new SocietyAudit { People = people, Dependents = s.Dependents, WorkingAge = adults, Births = births, Deaths = deaths, MigrationIn = incoming, MigrationOut = outgoing,
                Matured = matured, PopulationExits = exits, IdentityWithdrawals = identityWithdrawals, LostQualifications = qualificationLoss, LostTraining = trainingLoss, Qualified = s.Qualified, NewQualifications = newQualifications,
                CareNeed = patients, CareCompleted = careDone, ExternalCareCompleted = externalCompleted, MedicineUsed = medicineUsed, MedicineCareWorkers = medicineCareWorkers, HouseholdUnits = s.HouseholdUnits, NewHouseholds = newHouseholds, HouseholdFormationWorkers = householdWorkers, UnpairedAdults = s.PendingAdults, TrainingPostponed = trainingAllowed?0:Math.Max(0,adults-s.Qualified-active-pending), CareWorkers = careWorkers, CareWaiting = s.CareWaiting,
                Students = students, Teachers = teachers, Enrolled = enrolled, TrainingCompleted = completed.Sum(c => c.Count),
                ProductiveWorkers = pool, ProductiveUnits = units, QualifiedProductive = qualifiedPool, QualifiedServiceWorkers = qualifiedService,
                ServiceLaborRequested = account.ServiceLaborDue, ServiceWorkers = serviceWorkers, PublicLaborRequested = account.PublicLaborDue, PublicLaborUsed = publicWorkers,
                HouseholdFoodNeed = Ratio(config.NeedPerMonth, s.Dependents, config.ReferencePeople), CustomPriority = p.CustomPriority };
            Require(pool+patients+careWorkers+students+teachers+publicWorkers+serviceWorkers+qualifiedService+householdWorkers <= adults, "Services exceeded physical worker pool");
            s.ObservedPeople = people; s.SeenBirths = account.Births; s.SeenDeaths = account.Deaths; s.SeenMigrationIn = account.MigrationIn; s.SeenMigrationOut = account.MigrationOut; s.LastMonth = month;
            s.Ledger.Add(month.ToString(CultureInfo.InvariantCulture), audit); ValidateState(s);
            return new SocietyPlan { State = s, Audit = audit, MedicineUsed = medicineUsed, ServiceWorkers = serviceWorkers, ProductiveWorkers = pool, ProductiveUnits = units, ReferenceWorkers = config.ReferencePeople-Ratio(config.ReferencePeople, p.DependentShareBp, Bp), QualifiedWorkers = s.Qualified, QualifiedServiceWorkers = qualifiedService };
        }
    }
}
