using MingMo.Core;

internal static class RulesChecks
{
    private static void Check(bool result,string message)
    {
        if(!result) throw new InvalidDataException(message);
    }

    private static MonthInput Workshop()
    {
        var i=new MonthInput { Month=8 };
        i.Options.Parameters["private_employment"]=new Record();
        i.Options.Parameters["private_employment"].Numbers["enabled"]=1;
        var site=new RegionSpec { Id="delta" };
        site.Numbers["textile_frames"]=3;
        i.Opening.Regions.Add(site.Id,site);
        var a=new Account {Id=site.Id,Location=site.Id,People=320,Need=12,Silver=13,
            WorkingCapital=3,Fiber=3,Yarn=0,Cloth=0,NonfarmWorkers=3};
        a.Numbers["earned_wage_budget"]=3;
        i.Accounts.Add(site.Id,a);
        i.State.Row(site.Id).Numbers["labor_requested"]=3;
        AddReceipt(i,"one","buyer_a",1,4);
        AddReceipt(i,"two","buyer_b",2,5);
        return i;
    }

    private static void AddReceipt(MonthInput i,string id,string buyer,long amount,int received)
    {
        var note=new Observation {Id=id,Topic="fiber_paid",Source="region:"+buyer,
            Recipient="region:delta",Status="received",SourceMonth=received-1,ReceivedMonth=received};
        note.Values.Text["origin"]="delta";
        note.Values.Text["destination"]=buyer;
        note.Values.Numbers["fiber"]=amount;
        note.Values.Numbers["silver"]=amount;
        note.Values.Refs.Add("payment/"+id);
        i.Known.Add(id,note);
        i.Accounts["delta"].Numbers["earned_wage_receipt/"+id]=amount;
    }

    private static DomainPlan Plan(Action<MonthInput> change)
    {
        var i=Workshop();
        change(i);
        var d=new DomainPlan();
        PrivateEmployment.Plan(i,d);
        Check(d.Industry.Count==0&&d.Flows.Count==0&&d.Regions.Count==0,"The planner cannot post money, people or goods");
        return d;
    }

    public static void Run()
    {
        var work=Plan(_=>{}).Facts.Single();
        Check(work.Subject=="delta"&&work.S("employer")=="delta"&&work.S("group")=="textile_workers"&&
            work.S("task")=="cotton_spinning"&&work.N("hours")==3&&work.N("unit_wage")==1&&
            work.Refs.SequenceEqual(new[]{"one","two"}),"Original owner and two received earnings cover the offered shifts");
        var negatives=new Dictionary<string,Action<MonthInput>> {
            ["disabled"]=i=>i.Options.Parameters.Clear(),
            ["closed term"]=i=>i.Options.Parameters["private_employment"].Numbers["stop_new/delta"]=8,
            ["no demand"]=i=>i.Accounts["delta"].Cloth=2,
            ["enough yarn"]=i=>i.Accounts["delta"].Yarn=4,
            ["no cotton"]=i=>i.Accounts["delta"].Fiber=0,
            ["no machine"]=i=>i.Opening.Regions["delta"].Numbers["textile_frames"]=0,
            ["no workers"]=i=>i.Accounts["delta"].NonfarmWorkers=0,
            ["no previous labor demand"]=i=>i.State.Row("delta").Numbers["labor_requested"]=0,
            ["only earmark and reserve"]=i=>i.Accounts["delta"].Silver=7,
            ["no operating income"]=i=>i.Accounts["delta"].Numbers["earned_wage_budget"]=0,
            ["spent receipts"]=i=>{i.Accounts["delta"].Numbers["earned_wage_receipt/one"]=0;
                                   i.Accounts["delta"].Numbers["earned_wage_receipt/two"]=0;},
            ["no received sales"]=i=>i.Known.Clear(),
            ["receipts belong to another producer"]=i=>{foreach(var o in i.Known.Values)o.Values.Text["origin"]="elsewhere";},
            ["not previously received"]=i=>{foreach(var o in i.Known.Values)o.ReceivedMonth=8;}
        };
        foreach(var test in negatives) Check(Plan(test.Value).Facts.Count==0,test.Key);
        Check(Plan(i=>i.Known.Remove("two")).Facts.Single().N("hours")==1,
            "One observed sale cannot release a second unseen sale");
        Check(Plan(i=>i.Accounts["delta"].Silver=8).Facts.Single().N("hours")==1,"The household reserve and cotton earmark stay protected");
        Check(Plan(i=>i.Accounts["delta"].NonfarmWorkers=1).Facts.Single().N("hours")==1,
            "Three units of money cannot book a second shift");
        Check(Plan(i=>i.Options.Parameters["private_employment"].Numbers["stop_new/delta"]=9).Facts.Single().N("hours")==3,
            "The expiry is exact and prospective");
        Console.WriteLine("PrivateEmployment: 1 positive, 14 exclusions and 4 capacity/source boundaries passed.");
    }
}
