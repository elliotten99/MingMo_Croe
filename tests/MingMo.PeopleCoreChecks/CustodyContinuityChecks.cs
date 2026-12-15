using System.Reflection;
using MingMo.Core;

internal static class CustodyContinuityChecks
{
    static int checks;
    static void Check(bool ok,string message)
    {
        checks++;
        if(!ok)throw new Exception(message);
    }
    static void Physical(bool roomAvailable)
    {
        const string from="jianghuai",to="songjiang",key="beneficiary/one",inbound="in",outbound="out";
        var world=Game.OpenNew(new WorldOptions{StartYear=1640,Seed=0},Game.EmploymentBaseline);
        var d=world.State;
        var close=typeof(World).GetMethod("CloseBeneficiaryCustody",BindingFlags.NonPublic|BindingFlags.Instance)!;
        var validate=typeof(World).GetMethod("ValidCustody",BindingFlags.NonPublic|BindingFlags.Static)!;
        bool Valid()=>(bool)validate.Invoke(null,new object[]{d})!;
        var room=new SortedDictionary<string,long>(StringComparer.Ordinal)
        {
            [from+">"+to]=roomAvailable?1:0,[to+">"+from]=roomAvailable?1:0
        };
        void Step(int month,long adults,long deaths=0)
        {
            var b=d.Batches[month]=new Batch{Month=month,Id="b"+month,CutoffExclusive=month*30};
            b.Facts["environment"]=new List<Fact>{new Fact{Topic="region_social_settled",
                Subject=month>=5?to:from,Numbers={["ordinary_adults_after"]=adults,["ordinary_adult_deaths"]=deaths}}};
            d.Month=month;d.Day=b.CutoffExclusive;
        }
        void Progress(int month,string id)
        {
            d.Batches[month].Facts["migration_progress"]=new List<Fact>{new Fact{Topic="migration_progress",
                Text={["ticket"]=id,["kind"]="other"},Numbers={["count"]=1},Refs={id}}};
        }
        void Apply()=>close.Invoke(world,new object[]{d,d.Batches[d.Month],room});
        d.FlowPools[inbound]=new FlowPool {Kind="migration",Status="settled",StartMonth=1,SettledMonth=2,
            Id=inbound,Origin="north_china",Destination=from,People=1};
        Step(1,1); Progress(1,inbound);
        Step(2,1);
        d.Batches[2].Facts["resident_arrival_group"]=new List<Fact>{
            new Fact{Topic="resident_arrival_group",Text={["ticket"]=inbound},Basis="original"}};
        var w=d.Accounts[key]=new Account{Id=key,Location=from,Silver=1,
            Text={["account_type"]="employment_beneficiary",["ticket"]=inbound,["agreement"]="job",
                ["received_in_person"]="paid"},Numbers={["beneficiary_count"]=1,["day"]=90}};
        Step(3,1); Apply();
        Check(w.S("custody_status")=="resident" && Valid(),"real single-person grant");
        w.Text["custody_region"]=to;
        Check(!Valid(),"unbacked relocation");
        w.Text["custody_region"]=from;
        // The private lot has already been purchased before the new departure.
        w.Silver=0;w.Grain=1;w.Text["grain_site"]=from;
        w.Numbers["acquired_day"]=91;w.Numbers["provision/day"]=91;
        w.Numbers["provision/grain_bought"]=1;w.Numbers["provision/silver_spent"]=1;
        Step(4,1);Progress(4,outbound);
        var trip=d.FlowPools[outbound]=new FlowPool{Id=outbound,Kind="migration",StartMonth=4,DueMonth=5,
            Origin=from,Destination=to,People=1,Load=1,Route={from+">"+to}};
        d.Batches[4].PostedFlows.Add(outbound);
        d.Accounts[from].MigrationOut++;
        Apply();
        Check(w.S("custody_status")=="transit" && w.People==0 && w.Grain==1 && Valid(),"unsettled relocation");
        Check(room.Values.All(v=>v==0) && trip.Load==(roomAvailable?2:1) &&
            w.S("grain_site")== (roomAvailable?outbound:from),"shared corridor capacity and custody");
        Step(5,1);
        trip.Status="settled";trip.SettledMonth=5;
        d.Batches[5].SettledFlows.Add(outbound);
        Apply();
        Check(w.S("custody_status")=="resident" && w.S("custody_region")==to &&
            w.S("custody_ticket")==outbound && w.S("grain_site")== (roomAvailable?to:from) && Valid(),
            "settled holder and inventory");
        var action=typeof(World).GetMethod("TrialFoodAction",BindingFlags.NonPublic|BindingFlags.Static)!;
        var meal=(Record)action.Invoke(null,new object[]{w,d.Accounts[to],151,0L,1L,1L,1L})!;
        Check(meal.N("grain_eaten")== (roomAvailable?1:0),"unshipped goods eaten elsewhere");
        Step(6,0,1);
        d.Accounts[to].Deaths++;
        Apply();
        Check(w.S("custody_status")=="estate" && Valid() && w.Grain==1,"estate cannot evaporate");
    }

    static void Draw()
    {
        var choose=typeof(World).GetMethod("SampleHolders",BindingFlags.NonPublic|BindingFlags.Static)!;
        var residents=Enumerable.Range(1,5).Select(i=>new Account{Id=i.ToString(),Text={["custody_key"]=i.ToString()}}).ToArray();
        string Pick(IEnumerable<Account> entries,long count,long seed) =>
            string.Join("",((Account[])choose.Invoke(null,new object[]{entries,5L,count,seed,"x",12,"departure"})!).Select(x=>x.Id));
        var picked=new HashSet<string>();
        for(int seed=0;seed<20;seed++)
        {
            var draw=Pick(residents,2,seed);picked.Add(draw);
            Check(draw.Length==2 && draw==Pick(residents.Reverse(),2,seed),"order or unbalanced split");
        }
        Check(picked.Count>1 && Pick(residents,0,1)=="" && Pick(residents,5,1)=="12345","fixed outcome or census drift");
    }

    public static void Run()
    {
        var region=new Account { Id="place", People=7, MigrationOut=3, Deaths=1 };
        var wallet=new Account { Id="beneficiary/1", Location=region.Id, Silver=1,
            Text={["received_in_person"]="wage",["food_quote"]="offer"},
            Numbers={["day"]=30,["beneficiary_count"]=1,["food_price"]=1,["food_offered"]=1} };
        var action=typeof(World).GetMethod("TrialFoodAction",BindingFlags.NonPublic|BindingFlags.Static)!;
        Record Read()=> (Record)action.Invoke(null,new object[]{wallet,region,31,2L,1L,1L,2L})!;
        Check(Read().S("reason")=="presence_unknown","unattributed departures cannot prove survival");
        wallet.Text["custody_status"]="resident";
        wallet.Text["custody_region"]=region.Id;
        wallet.Text["custody_receipt"]="witness";
        wallet.Numbers["custody_out"]=3;
        wallet.Numbers["custody_dead"]=1;
        wallet.Numbers["custody_day"]=30;
        Check(Read().S("choice")=="buy","a tracked survivor lost access after other people left");
        region.MigrationOut++;
        Check(Read().S("choice")=="wait","stale receipt spent");
        region.MigrationOut--;
        foreach(var state in new[]{"transit","estate","unresolved"})
        {
            wallet.Text["custody_status"]=state;
            Check(Read().N("present")==0,"inaccessible holder spent: "+state);
        }
        Draw(); Physical(true); Physical(false);
        Console.WriteLine($"PASS employment-custody checks={checks}");
    }
}
