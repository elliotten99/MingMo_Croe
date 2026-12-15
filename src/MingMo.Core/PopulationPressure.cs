using System;
using System.Globalization;
using System.Linq;
using System.Numerics;
using MingMo.Core.People.Nature;

namespace MingMo.Core
{
    public sealed class PopulationPressurePlan
    {
        public Record State=new Record(), Audit=new Record();
        public long NutritionWorkLossBp, FrailtyBp, MigrationPressure;
    }
    // Persistent cohort attributes, not a second census or food account. The
    // reported groups partition the actual opening residents every period.
    public static class PopulationPressure
    {
        const long Bp=10000;
        static void Need(bool ok,string text){if(!ok)throw new ArgumentException(text);}
        static long Ratio(long a,long b,long denominator){Need(a>=0&&b>=0&&denominator>0,"Invalid pressure ratio");return checked((long)((BigInteger)a*b/denominator));}
        static Record Copy(Record x){var y=new Record();foreach(var n in x.Numbers)y.Numbers.Add(n.Key,n.Value);foreach(var t in x.Text)y.Text.Add(t.Key,t.Value);y.Refs.AddRange(x.Refs);return y;}
        public static Record Initial(long people=0)
        {
            var r=new Record();r.Text["schema"]="population-pressure/1";
            foreach(string n in new[]{"month","nutrition_debt_bp","frailty_bp","shortage_months","distress_months","recovery_months","livelihood_backlog","seen_migration_in","seen_migration_out","seen_births","seen_deaths","window_count"})r.Numbers[n]=0;
            r.Numbers["observed_people"]=people;return r;
        }
        public static PopulationPressurePlan Advance(string region,int month,Record old,Account residents,Record food,Record social,Record recovery,Fact committedLife=null,bool boundPriorCare=true)
            => Advance(region,month,old,residents,food,social,recovery,committedLife,boundPriorCare,null);

        internal static PopulationPressurePlan Advance(string region, int month, Record old, Account residents, Record food,
            Record social, Record recovery, Fact committedLife, bool boundPriorCare, Record vital)
        {
            Need(old!=null&&old.S("schema")=="population-pressure/1"&&month==old.N("month")+1&&residents.People>=0,"Pressure clock does not match the World");
            var s=Copy(old);long incoming=residents.MigrationIn-old.N("seen_migration_in"),outgoing=residents.MigrationOut-old.N("seen_migration_out");
            long births=residents.Births-old.N("seen_births"),deaths=residents.Deaths-old.N("seen_deaths");
            Need(incoming>=0&&outgoing>=0&&births>=0&&deaths>=0&&(BigInteger)old.N("observed_people")+births-deaths+incoming-outgoing==residents.People,"Actual demographic basis does not match the resident account");
            if (committedLife != null)
            {
                Need(committedLife.Topic == CommittedGroupLife.RegionTopic && committedLife.Subject == region &&
                    committedLife.N("month", -1) == month - 1 && !string.IsNullOrWhiteSpace(committedLife.Basis),
                    "Life postings belong to a different region or cutoff");
                long actualBirths = committedLife.N("births", -1), actualDeaths = committedLife.N("deaths", -1);
                long actualIn = committedLife.N("migration_in", -1), actualOut = committedLife.N("migration_out", -1);
                if (vital == null)
                {
                    Need(actualBirths == births && actualDeaths == deaths && actualIn == incoming && actualOut == outgoing,
                        "Life postings disagree with the real resident account");
                }
                else
                {
                    // Consecutive pre-transfer censuses span the prior boundary
                    // transfers and this month's already settled arrivals. Life
                    // events from the prior batch are evidence, never new losses.
                    Need(actualBirths == old.N("posted_births") && actualDeaths == old.N("posted_deaths") &&
                        actualIn >= old.N("posted_arrivals") && actualOut >= old.N("posted_departures") &&
                        actualIn - old.N("posted_arrivals") + vital.N("month_incoming") == incoming &&
                        actualOut - old.N("posted_departures") + vital.N("month_outgoing") == outgoing,
                        "The daily migration and vital windows disagree");
                }
            }
            if (vital != null)
            {
                Need(births == vital.N("month_births") && deaths == vital.N("month_deaths"),
                    "Vital postings disagree with the resident account");
                s.Numbers["posted_births"] = births;
                s.Numbers["posted_deaths"] = deaths;
                s.Numbers["posted_arrivals"] = vital.N("month_incoming");
                s.Numbers["posted_departures"] = vital.N("month_outgoing");
            }
            Need(old.N("nutrition_debt_bp")>=0&&old.N("nutrition_debt_bp")<=Bp&&old.N("frailty_bp")>=0&&old.N("frailty_bp")<=Bp,"Invalid saved nutrition or frailty");
            long stayers=Math.Max(0,residents.People-Math.Min(residents.People,checked(incoming+births)));
            s.Numbers["nutrition_debt_bp"]=Ratio(s.N("nutrition_debt_bp"),stayers,Math.Max(1,residents.People));
            s.Numbers["frailty_bp"]=Ratio(s.N("frailty_bp"),stayers,Math.Max(1,residents.People));
            bool known=food!=null&&food.Numbers.ContainsKey("need")&&food.Numbers.ContainsKey("consumed")&&food.Numbers.ContainsKey("production");
            long deficit=known?Math.Max(0,food.N("need")-food.N("consumed")):0;
            long ratio=known?Math.Min(Bp,Ratio(deficit,Bp,Math.Max(1,food.N("need")))):0;
            if(known)
            {
                int slot=(month-2)%12;string suffix=slot.ToString(CultureInfo.InvariantCulture);
                s.Numbers["window_need/"+suffix]=food.N("need");s.Numbers["window_output/"+suffix]=food.N("production");
                s.Numbers["window_count"]=Math.Min(12,s.N("window_count")+1);
                if(deficit>0){s.Numbers["shortage_months"]++;s.Numbers["recovery_months"]=0;s.Numbers["nutrition_debt_bp"]=Math.Min(Bp,s.N("nutrition_debt_bp")+Ratio((ratio+1)/2,stayers,Math.Max(1,residents.People)));}
                else{s.Numbers["shortage_months"]=0;s.Numbers["recovery_months"]++;}
            }
            long debt=s.N("nutrition_debt_bp"),frail=s.N("frailty_bp"),people=residents.People;
            if(s.N("shortage_months")>=3&&debt>=2500)frail=Math.Min(5000,frail+Math.Min(1000,debt/8));
            long backlog=Math.Min(people/3,s.N("livelihood_backlog"));
            if(s.N("shortage_months")>=2)backlog=Math.Min(people/3,backlog+Math.Max(1,Ratio(people,ratio,100000)));
            if(outgoing>incoming)backlog=Math.Min(people/3,backlog+(outgoing-incoming+3)/4);
            long publicCare=recovery==null || social==null ? 0 :
                Math.Min(Math.Max(0,social.N("care_waiting")),Math.Max(0,recovery.N("care_units")));
            long localCare=social==null?0:Math.Max(0,social.N("care_completed"));
            long usedMedicine=social==null?0:Math.Max(0,social.N("medicine_used"));
            // A local treatment belongs to a prior resident. Anonymous deaths and
            // departures can exhaust that subset even when arrivals replace every
            // lost resident. No receipt establishes which of the exits was treated.
            long localLower=localCare, medicineLower=Math.Min(localCare,usedMedicine);
            long localUpper=localCare, medicineUpper=medicineLower;
            if(boundPriorCare)
            {
                long previous=old.N("observed_people");
                Need(localCare<=previous && usedMedicine<=localCare,"Unbacked local care or medicine");
                long priorLost=previous-stayers;
                localLower=Math.Max(0,localCare-priorLost);
                medicineLower=Math.Max(0,usedMedicine-priorLost);
                // World clears departures before the period's arrivals settle.
                // Births could absorb anonymous losses, arrivals cannot.
                long possibleStayers=vital == null ? Math.Max(0,people-incoming) : Math.Min(previous,people);
                localUpper=Math.Min(localCare,possibleStayers);
                medicineUpper=Math.Min(usedMedicine,possibleStayers);
            }
            // Public care has already been capped by the surviving waiting list.
            // Count overlapping visits once. Medication improves the same visit,
            // it does not add another patient.
            long supported=Math.Max(localLower,publicCare);
            long proof=checked(supported+medicineLower);
            long reconstruction=recovery==null?0:Math.Max(0,recovery.N("reconstruction_units"));
            long repaired=Math.Min(Math.Min(backlog,old.N("livelihood_backlog")),reconstruction);backlog-=repaired;
            long nutritionRecovered=0,frailtyRecovered=0;
            if(known&&deficit==0&&s.N("recovery_months")>=2)
            {
                nutritionRecovered=Math.Min(debt,500+Math.Min(1500,Ratio(proof,Bp,Math.Max(1,people))));debt-=nutritionRecovered;
                if(proof>0){frailtyRecovered=Math.Min(frail,Math.Max(1,Ratio(proof,Bp,Math.Max(1,people))));frail-=frailtyRecovered;}
            }
            s.Numbers["nutrition_debt_bp"]=debt;s.Numbers["frailty_bp"]=frail;s.Numbers["livelihood_backlog"]=backlog;
            s.Numbers["distress_months"]=debt>0||frail>0||backlog>0?s.N("distress_months")+1:0;
            long need=s.Numbers.Where(p=>p.Key.StartsWith("window_need/",StringComparison.Ordinal)).Sum(p=>p.Value);
            long produced=s.Numbers.Where(p=>p.Key.StartsWith("window_output/",StringComparison.Ordinal)).Sum(p=>p.Value);
            long carrying=need>0?Math.Min(20000,Ratio(produced,Bp,need)):0;
            long risky=Ratio(people,Math.Max(debt,frail),Bp);long migration=0;
            if(s.N("distress_months")>=2||outgoing>incoming)
            {
                long pressure=Math.Max(debt/2,frail);if(backlog>0&&s.N("window_count")==12)pressure=Math.Max(pressure,Math.Max(0,Bp-carrying)/2);
                migration=Math.Min(people/2,Math.Max(Ratio(people,pressure,Bp),backlog));
            }
            // Stable integer partition of the actual population, never extra people.
            long infirm=Ratio(people,frail,Bp),strained=Ratio(people-infirm,debt,Bp);
            long recovering=known&&deficit==0&&debt+frail>0?Math.Min(people-infirm-strained,Math.Max(1,boundPriorCare?supported:proof)):0;
            var a=new Record();a.Text["region"]=region;a.Text["basis"]="actual_prior_consumption_and_flows;synthetic_response_rates";
            a.Text["condition"]=s.N("recovery_months")>0&&(debt>0||frail>0)?"recovering":debt>0||frail>0||backlog>0?"strained":"stable";
            if(boundPriorCare)
            {
                a.Numbers["local_care_lower"]=localLower;
                a.Numbers["local_care_upper"]=localUpper;
                a.Numbers["medicated_care_lower"]=medicineLower;
                a.Numbers["medicated_care_upper"]=medicineUpper;
                a.Numbers["supported_care_patients"]=supported;
            }
            a.Numbers["as_of"]=month;a.Numbers["history_known"]=known?1:0;a.Numbers["distress_months"]=s.N("distress_months");a.Numbers["shortage_months"]=s.N("shortage_months");a.Numbers["recovery_months"]=s.N("recovery_months");
            a.Numbers["people_at_risk"]=risky;a.Numbers["nutrition_debt_bp"]=debt;a.Numbers["infirm"]=infirm;a.Numbers["strained"]=strained;a.Numbers["recovering"]=recovering;a.Numbers["stable_people"]=people-infirm-strained-recovering;
            a.Numbers["newcomers_unassessed"]=Math.Min(people,incoming);a.Numbers["actual_people"]=people;a.Numbers["actual_migration_in"]=incoming;a.Numbers["actual_migration_out"]=outgoing;a.Numbers["carrying_ratio_bp"]=carrying;a.Numbers["carrying_complete_year"]=s.N("window_count")==12?1:0;
            a.Numbers["livelihood_backlog"]=backlog;a.Numbers["livelihood_repaired"]=repaired;a.Numbers["nutrition_recovered_bp"]=nutritionRecovered;a.Numbers["frailty_recovered_bp"]=frailtyRecovered;a.Numbers["migration_pressure"]=migration;
            s.Numbers["month"]=month;s.Numbers["seen_migration_in"]=residents.MigrationIn;s.Numbers["seen_migration_out"]=residents.MigrationOut;s.Numbers["seen_births"]=residents.Births;s.Numbers["seen_deaths"]=residents.Deaths;s.Numbers["observed_people"]=people;
            return new PopulationPressurePlan{State=s,Audit=a,NutritionWorkLossBp=Ratio(Math.Min(3000,debt/3),Bp-frail,Bp),FrailtyBp=frail,MigrationPressure=migration};
        }
    }
}
