using System;
using System.Linq;
using MingMo.Core;

internal static class Program
{
    private static int count;
    private static void Check(bool ok,string why){if(!ok)throw new Exception(why);count++;}
    private static void Reject(Action action,string why)
    {try{action();}catch(InvalidOperationException){count++;return;}throw new Exception("accepted "+why);}
    private static MonthInput Input(int month=1)
    {
        var i=new MonthInput{Month=month};var p=new MingMo.Core.Record();p.Numbers["enabled"]=1;
        i.Options.Parameters.Add("private_employment",p);
        i.Opening.Regions.Add("r",new RegionSpec{Id="r",People=100,SaleReserveMonths=2});
        i.Accounts.Add("r",new Account{Id="r",People=100,Grain=40,Need=10});
        i.Assets.Add("r/housing",new AssetStock{Region="r",Family="housing",CapacityUnit="resident_place",Sound=100,Opening=100,CapacityPerUnit=1});
        return i;
    }
    private static DomainPlan Plan(MonthInput i,long workers=6)
    {
        var p=new DomainPlan();p.Regions.Add("r",new RegionSettlement{NonfarmWorkers=workers,Produced=0,Consumed=10,Need=10});
        WageLivelihoodRules.Plan(i,p);return p;
    }
    private static Fact Result(DomainPlan p){return p.Facts.Single(f=>f.Topic=="private_wage_labor_available");}
    private static Fact Pay(int asOf=1,long hours=1)
    {
        var f=new Fact{Topic="private_wage_settled",Subject="r",Basis="actual-contract/"+asOf};
        f.Text["employer"]="r";f.Text["worker_group"]="textile_workers";f.Text["recipient"]="wage:r:textile_workers";f.Text["task"]="cotton_spinning";
        f.Numbers["as_of"]=asOf;f.Numbers["worked_hours"]=hours;f.Numbers["paid_silver"]=hours;f.Numbers["output_units"]=hours;return f;
    }
    private static MonthInput Next(DomainPlan old,bool pay=true)
    {
        var i=Input(2);i.State=old.State;
        if(pay)i.PreviousFacts["settlement"]=new System.Collections.Generic.List<Fact>{Pay()};return i;
    }
    private static void Main()
    {
        var first=Plan(Input());Check(Result(first).N("workers")==1,"first trial is finite");
        var paid=Next(first);var second=Plan(paid);Check(Result(second).N("workers")==2&&Result(second).N("renewal_willing_lower_bound")==1,"real previous pay changes next work choice");
        Check(Result(Plan(Next(first,false))).N("workers")==1,"missing pay does not renew a known paid group");
        var off=Next(first);off.Options.Parameters["private_employment"].Numbers["wage_feedback_enabled"]=0;
        Check(Result(Plan(off)).N("workers")==1,"single feedback control preserves the trial");
        Check(Result(second).Refs.SequenceEqual(new[]{"actual-contract/1"}),"actual receipt is cited");
        Check(paid.Accounts["r"].People==100&&paid.Accounts["r"].Grain==40&&paid.Accounts["r"].Silver==0,"nature moves no people or money or grain");
        Check(second.Regions["r"].NonfarmWorkers==6&&second.Regions["r"].Produced==0,"availability creates no work or output");
        var scarce=Next(first);scarce.Accounts["r"].Grain=10;
        Check(Result(Plan(scarce)).N("workers")==1&&Result(Plan(scarce)).N("food_secure")==0,"no food reserve means no expanded trial");
        var scarceOff=Next(first);scarceOff.Accounts["r"].Grain=10;scarceOff.Options.Parameters["private_employment"].Numbers["wage_feedback_enabled"]=0;
        Check(Result(Plan(scarceOff)).N("workers")==1,"feedback off cannot use receipt to cancel the independent trial");
        var homeless=Next(first);homeless.Assets["r/housing"].Sound=99;
        Check(Result(Plan(homeless)).N("workers")==1,"crowding does not generate another slot");
        var unknown=Next(first);unknown.Assets.Clear();Check(Result(Plan(unknown)).N("workers")==1,"unknown housing is not free capacity");
        var departed=Next(first);departed.Accounts["r"].MigrationOut=1;
        Check(Result(Plan(departed)).N("renewal_willing_lower_bound")==0,"exits cannot retain an absent paid worker");
        var dead=Next(first);dead.Accounts["r"].Deaths=1;Check(Result(Plan(dead)).N("renewal_willing_lower_bound")==0,"deaths do not leave an immortal work group");
        Check(Result(Plan(Next(first),0)).N("workers")==0,"no allocated nonfarm shift means no accepted work");
        var disabled=Input();disabled.Options.Parameters["private_employment"].Numbers["enabled"]=0;Check(Plan(disabled).Facts.Count==0,"explicit global switch off");
        var legacy=Input();legacy.Options.Parameters.Clear();var noChange=Plan(legacy);
        Check(noChange.Facts.Count==0&&noChange.State.Rows.Count==0,"legacy feature off is unchanged");
        var duplicate=Next(first);duplicate.PreviousFacts["settlement"].Add(Pay());Check(Result(Plan(duplicate)).N("source_worked_hours")==1,"duplicate receipt is not double pay");
        var conflicting=Next(first);conflicting.PreviousFacts["settlement"].Add(Pay(1,2));Reject(()=>Plan(conflicting),"conflicting source identity");
        var unpaid=Next(first);unpaid.PreviousFacts["settlement"][0].Numbers["paid_silver"]=0;Reject(()=>Plan(unpaid),"unpaid proposal");
        var unworked=Next(first);unworked.PreviousFacts["settlement"][0].Numbers["output_units"]=0;Reject(()=>Plan(unworked),"unmade output");
        var future=Next(first);future.PreviousFacts["settlement"][0].Numbers["as_of"]=2;Reject(()=>Plan(future),"same-period pay");
        var other=Next(first);other.PreviousFacts["settlement"][0].Text["recipient"]="wage:else:textile_workers";Reject(()=>Plan(other),"another recipient");
        var excess=Next(first);excess.PreviousFacts["settlement"][0]=Pay(1,2);Reject(()=>Plan(excess),"pay above the original willing pool");
        var missing=Input(2);Reject(()=>Plan(missing),"changed feature without prior state");
        var reversed=Next(Plan(Input()));reversed.State.Rows["wage-choice/r"].Numbers["migration_out"]=1;Reject(()=>Plan(reversed),"reversed migration counter");
        for(long available=0;available<10;available++)for(long exits=0;exits<6;exits++)
        {
            var n=WageLivelihoodRules.Choose(available,1,4,exits,true,true);
            Check(n>=0&&n<=available,"one actual work pool bounds all choices");
        }
        Check(first.State.Rows["wage-choice/r"].N("month")==1,"next choice cannot mutate the prior snapshot");
        Check(Result(Plan(Next(first))).N("workers")==2,"same source snapshot replays the same choice");
        var fullOptions=new WorldOptions{StartYear=1644,Seed=29,HistoryEnabled=false};
        fullOptions.Parameters["private_employment"]=new MingMo.Core.Record();
        fullOptions.Parameters["private_employment"].Numbers["enabled"]=1;
        var opening=Geography.Create(fullOptions);var realOpening=Game.Open(fullOptions).State.Accounts;
        var full=EnvironmentRules.Plan(new MonthInput{Options=fullOptions,Opening=opening,State=EnvironmentRules.Initial(opening),
            Accounts=realOpening,Month=1,Day=30,Year=opening.StartYear,MonthOfYear=opening.StartMonth,Seed=29});
        Check(full.Regions.Count==19&&full.Facts.Count(f=>f.Topic=="private_wage_labor_available")==19,"ordinary nineteen-region nature interface has no employer whitelist");
        Check(full.Facts.Where(f=>f.Topic=="private_wage_labor_available").All(f=>f.N("workers")<=full.Regions[f.Subject].NonfarmWorkers),"full-region willingness stays in actual nature allocation");
        Check(full.Facts.Where(f=>f.Topic=="private_wage_labor_available").All(f=>f.N("source_paid_silver")==0),"an ordinary opening is not a fabricated wage receipt");
        MingMo.Tests.EnvironmentChecks.Run();
        Console.WriteLine("WageLivelihoodChecks "+count+" assertions passed; existing EnvironmentChecks passed");
    }
}
