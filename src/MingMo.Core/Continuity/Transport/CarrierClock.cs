using System;
using System.Collections.Generic;

namespace MingMo.Core.Continuity
{
    // The units are service places held for one unfinished leg. They are not
    // a census of people on the road. Ratios here are model assumptions, not
    // observations about a named city, dynasty, year or opening service.
    internal static class CarrierClock
    {
        internal const string Prefix="carrier/";
        internal const string Traffic="traffic/", OnEdge="traffic_edge/";
        private const int Shift=8*3600;

        private static long SelfCarry(long homes,long hands)
        {
            long participating=Math.Min(homes,hands/2);
            return participating==0?0:(participating+2)/3;
        }

        private static long Places(long hands,long gross,long loss) =>
            Math.Min(hands,Math.Max(0,gross-loss));

        // An estimate uses the local roster now known, before today's traffic,
        // weather and attrition. The first repair works off the outstanding
        // unit on the closed ticket. Later shifts assume this roster persists.
        // Do not issue a vehicle, book a passage or change any progress here.
        internal static (long places,long repair,long shifts,long team,long cart) Estimate(Record r,long hands)
        {
            long basic=SelfCarry(r.N("households"),hands);
            long unit=Math.Max(1,basic), booked=r.N("committed_away");
            long gross=checked(basic+r.N("teams")+3*r.N("equipment"));
            long wear=r.N("wear"), work=r.N("wear_unit");
            long Free(long size,long damage) => Math.Max(0,Places(hands,size,damage/unit)-booked);
            long current=Free(gross,wear);
            long gain=0, shifts=0;
            if(wear>=work && Free(gross,0)>current)
            {
                // To release the next place the remaining whole loss must be
                // strictly less than the unused gross capacity.
                long left=wear-work;
                gain=Free(gross,left)-current;
                shifts=1+Math.Max(0,left/unit-(gross-booked-current)+1);
            }
            return (current,gain,shifts,Free(checked(gross+1),wear)-current,
                Free(checked(gross+3),wear)-current);
        }

        // Households can carry their own small consignments before there is
        // a specialist industry. At least two fit hands permit one such pool.
        // A local organization can handle more, but still needs operators.
        internal static void Roster(Record r,long people,long homes,long hands)
        {
            hands=Math.Max(0,Math.Min(hands,people));
            long basic=SelfCarry(homes,hands);
            long organization=checked(r.N("teams")+3*r.N("equipment"));
            long maintenance=Math.Max(1,basic);
            long loss=r.N("wear")/maintenance;
            var n=r.Numbers;
            n["hands"]=hands;
            n["households"]=homes;
            n["self_carry"]=basic;
            n["wear_unit"]=maintenance;
            n["wear_loss"]=loss;
            n["specialist_places"]=organization;
            n["places"]=Places(hands,checked(basic+organization),loss);
        }

        // Today's requests cannot alter today's offer. Idleness disperses an
        // organized team. Work on a partially made kit retains its own clock.
        internal static Record Plan(Record old,long available,long timber,long lost)
        {
            var r=Prepare(old);
            Reserve(r,LegacyAssignment(r,timber),available,timber);
            Work(r,lost);
            return r;
        }

        internal static Record Prepare(Record old)
        {
            var r=EnvironmentRules.CloneRecord(old);
            var n=r.Numbers;
            n["timber_today"]=n["workers"]=n["worked_today"]=n["stopped_today"]=0;
            r.Text["completed"]="";
            if(r.N("idle_days")>0 && r.N("idle_days")%30==0 && r.N("teams")>r.N("teams_away"))
            {
                n["teams"]--;
                n["disbanded"]=checked(r.N("disbanded")+1);
            }
            return r;
        }

        // A still live queue can sustain the target as memory fades. It
        // cannot be capitalized again on each day of the same refusal.
        internal static long InvestmentDemand(Record r) =>
            Math.Max(r.N("investment_memory",r.N("pressure")),r.N("grain_backlog"));

        internal static long Shortage(Record r)
        {
            long target=InvestmentDemand(r)/Math.Max(3,r.N("wear_unit")/3);
            long built=checked(r.N("teams")+3*r.N("equipment"));
            return built+r.N("self_carry")<r.N("hands")?Math.Max(0,target-built):0;
        }

        internal static string LegacyAssignment(Record r,long timber)
        {
            long gap=Shortage(r);
            return r.N("wear")>=r.N("wear_unit")?"maintenance":
                gap>=3 && r.N("teams")>0 && timber>0?"equipment":gap>0?"organization":"";
        }

        // Only a shift capable of finishing a kit locks timber. Its actual
        // duration is still unknown at the time the workshop gets its stock.
        internal static long Reserve(Record r,string task,long available,long timber)
        {
            r.Text["assignment"]=task;
            r.Text["hold"]="";
            if(task=="")return 0;
            if(available<=0)
            {
                r.Text["hold"]="no_free_shift";
                return 0;
            }
            if(Seconds(task)==0 || task=="maintenance" && r.N("wear")<r.N("wear_unit") ||
                task=="organization" && Shortage(r)==0 ||
                task=="equipment" && (Shortage(r)<3 || r.N("teams")<=0 || timber<=0))
                throw new InvalidOperationException("Invalid local carrier assignment");
            r.Numbers["workers"]=1;
            return TimberHold(r,task,r.N("workers"));
        }

        internal static long TimberHold(Record prior,string task,long workers)=>
            task=="equipment" && workers>0 && prior.N("progress/equipment")+Shift>=Seconds(task)?1:0;

        internal static void Work(Record r,long lost)
        {
            if(r.N("workers")==0)return;
            if(lost<0 || lost>Shift)throw new InvalidOperationException("Invalid relay working time");
            var n=r.Numbers;
            string task=r.S("assignment");
            n["worked_today"]=Shift-lost;
            n["stopped_today"]=lost;
            n["work_seconds"]=checked(r.N("work_seconds")+Shift-lost);
            if(lost==Shift)r.Text["hold"]="weather";
            string key="progress/"+task;
            long required=Seconds(task);
            long worked=r.N(key)+Shift-lost;
            n[key]=worked%required;
            if(worked<required)return;
            r.Text["completed"]=task;
            if(task=="maintenance")
            {
                long maintenance=r.N("wear_unit");
                n["wear"]=checked(r.N("wear")-maintenance);
                n["maintained"]=checked(r.N("maintained")+maintenance);
            }
            else if(task=="equipment")
            {
                n["timber_today"]=1;
                n["timber_used"]=checked(r.N("timber_used")+1);
                n["equipment"]=checked(r.N("equipment")+1);
            }
            else n["teams"]=checked(r.N("teams")+1);
        }

        internal static int Seconds(string task) => task switch
        {
            "maintenance"=>Shift,
            "equipment"=>Shift*3,
            "organization"=>Shift*2,
            _=>0
        };

        // A retry is a queue-day, never another movement. Wear is supported
        // only by actual handling. Integer memory fades without new business.
        internal static long Remember(long before,long signal) =>
            checked(before-(before+6)/7+signal);

        // The seller has the funded order in hand. Maintain a high-water
        // mark per order, never per route or per buyer.
        internal static void Refused(Record order,int day,long missing)
        {
            long peak=order.N("refusal_peak");
            var n=order.Numbers;
            n["refusal_days"]=order.N("refusal_day")==day-1?order.N("refusal_days")+1:1;
            n["refusal_day"]=day;
            n["refusal_units"]=missing;
            n["refusal_peak"]=Math.Max(peak,missing);
            n["refusal_new"]=Math.Max(0,missing-peak);
        }

        internal static void Observe(Record r,Record traffic,int day,IEnumerable<Record> orders)
        {
            long fresh=0,repeat=0,backlog=0,age=0;
            foreach(var order in orders)
            {
                fresh=checked(fresh+order.N("refusal_new"));
                repeat=checked(repeat+order.N("refusal_units")-order.N("refusal_new"));
                // Partial shipment ends this contract. Its unfilled portion
                // still counts in today's refusal ledger but is no longer live.
                if(order.S("stage")!="at_market" || order.N("expires")<=day)continue;
                backlog=checked(backlog+order.N("refusal_units"));
                age=Math.Max(age,order.N("refusal_days"));
            }
            long passed=0;
            foreach(string key in new[]{"outbound","through","inbound","denied"})
            {
                long count=traffic?.N(key)??0;
                if(count<0)throw new InvalidOperationException("Negative relay activity");
                r.Numbers[key]=count;
                r.Numbers[key+"_total"]=checked(r.N(key+"_total")+count);
                if(key!="denied")passed=checked(passed+count);
            }
            long signal=checked(passed+r.N("denied"));
            var n=r.Numbers;
            n["day"]=day;
            if(fresh+repeat>r.N("denied"))throw new InvalidOperationException("Unrecorded grain refusal");
            n["grain_new"]=fresh;
            n["grain_repeat"]=repeat;
            n["grain_backlog"]=backlog;
            n["grain_wait_days"]=age;
            n["investment_memory"]=Remember(r.N("investment_memory",r.N("pressure")),signal-repeat);
            n["pressure"]=Remember(r.N("pressure"),signal);
            n["idle_days"]=signal==0?r.N("idle_days")+1:0;
            n["wear"]=checked(r.N("wear")+passed);
            // A handling kit is finite. Actual use wears one out after
            // sixty units per kit, even if no new local demand appears.
            if(r.N("equipment")>0)
            {
                long use=checked(r.N("equipment_use")+passed);
                long broken=Math.Min(use/60,r.N("equipment"));
                n["retired"]=checked(r.N("retired")+broken);
                n["equipment"]=r.N("equipment")-broken;
                n["equipment_use"]=r.N("equipment")==0?0:use%60;
            }
        }
    }
}
