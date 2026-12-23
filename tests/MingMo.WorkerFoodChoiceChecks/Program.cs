using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using MingMo.Core;
using Record=MingMo.Core.Record;

internal static class Program
{
    private static int count;
    private static void Check(bool ok,string why){if(!ok)throw new Exception(why);count++;}
    private static void Reject<T>(Action action,string reason) where T:Exception
    {
        try { action(); }
        catch(T error) when (error.GetType()==typeof(T) && error.Message==reason) { count++;return; }
        throw new Exception("expected rejection: "+reason);
    }
    private static MonthInput Input()
    {
        var i=new MonthInput{Month=4};
        i.Options.Parameters["private_employment"]=new Record();i.Options.Parameters["private_employment"].Numbers["enabled"]=1;
        i.Options.Parameters["earned_livelihood"]=new Record();i.Options.Parameters["earned_livelihood"].Numbers["enabled"]=1;
        i.Opening.Regions["r"]=new RegionSpec{Id="r",People=100,NeedPerMonth=10,SaleReserveMonths=2};
        i.Accounts["r"]=new Account{Id="r",People=100,Grain=100,Need=10};
        var purse=new Account{Id="wage:r:textile_workers",Location="r",Silver=3};
        purse.Text["last_wage_basis"]="private-work/r/1/cotton_spinning";
        purse.Numbers["last_wage_month"]=1;purse.Numbers["last_wage_hours"]=1;
        purse.Numbers["last_wage_migration_out"]=0;purse.Numbers["last_wage_deaths"]=0;
        i.Accounts[purse.Id]=purse;
        var old=i.State.Row("wage-choice/r");old.Numbers["month"]=3;old.Numbers["nonfarm_workers"]=6;old.Numbers["available_workers"]=1;
        var nature=i.State.Row("region/r");nature.Numbers["last_month"]=3;nature.Numbers["hunger_shortfall"]=1;
        var offer=new Observation{Id="actual-quote/r/2",Topic="worker_food_offer",Source="region:r",Recipient="region:r",Status="received",SourceMonth=2,DueMonth=3,ReceivedMonth=3};
        offer.Values.Text["seller"]="r";offer.Values.Text["buyer"]=purse.Id;
        offer.Values.Numbers["as_of"]=2;offer.Values.Numbers["valid_until"]=5;offer.Values.Numbers["grain"]=4;offer.Values.Numbers["unit_price"]=1;
        i.Known[offer.Id]=offer;return i;
    }
    private static DomainPlan Plan(MonthInput i,long consumed=10,long need=10)
    {
        var p=new DomainPlan();p.Regions["r"]=new RegionSettlement{NonfarmWorkers=6,Consumed=consumed,Need=need};
        WageLivelihoodRules.Plan(i,p);return p;
    }
    private static Account Purse(MonthInput i)=>i.Accounts["wage:r:textile_workers"];
    private static Observation Quote(MonthInput i)=>i.Known.Values.Single();
    private static long Amount(DomainPlan p,string topic)=>p.Facts.Where(f=>f.Topic==topic).Sum(f=>f.N("grain"));
    private static Fact Choice(DomainPlan p)=>p.Facts.Single(f=>f.Topic=="worker_food_choice");
    public static void Main()
    {
        var input=Input();var result=Plan(input);var bid=result.Facts.Single(f=>f.Topic=="worker_food_bid");
        Check(bid.N("grain")==1&&bid.N("max_unit_price")==1,"finite reserve with timely own local quote");
        Check(bid.N("risk_month")==3&&bid.N("wage_month")==1,"old legitimate pay is not expired with a message window");
        Check(bid.Refs.SequenceEqual(new[]{"private-work/r/1/cotton_spinning","actual-quote/r/2","region_environment_settled/r/3"}),"actual wage, quote and risk sources required");
        Check(Choice(result).S("risk_scope")=="local_shortfall_is_not_identified_group_hunger","risk does not identify this group as hungry");
        Check(result.Regions["r"].Consumed==10&&input.Accounts["r"].People==100&&Purse(input).Silver==3&&Purse(input).Grain==0,"intent never pays, feeds or creates people");
        Check(Amount(result,"worker_food_use")==0,"new requested purchase cannot be eaten in this batch");
        Check(!input.State.Rows["wage-choice/r"].Numbers.ContainsKey("food_risk_month"),"read-only prior snapshot remains untouched");
        Check(result.State.Rows["wage-choice/r"].N("food_risk_month")==3,"only bounded local risk memory is carried");
        var full=Input();full.State.Rows["region/r"].Numbers["hunger_shortfall"]=0;
        Check(Amount(Plan(full),"worker_food_bid")==0&&Choice(Plan(full)).S("choice")=="no_recent_known_local_risk","full household supply with no risk creates no buyer even with wages");
        var stored=Input();Purse(stored).Grain=1;var self=Plan(stored);
        Check(Amount(self,"worker_food_bid")==0&&Amount(self,"worker_food_use")==1,"own reserve prevents repurchase and offers old stock only");
        Check(Purse(stored).Grain==1&&self.Regions["r"].Consumed==10,"use proposal cannot itself debit or duplicate original consumption");
        Check(Amount(Plan(stored,0),"worker_food_use")==0,"zero original consumption cannot be replaced by an invented extra meal");
        Check(Amount(Plan(Input(),0,0),"worker_food_bid")==0,"zero original need means no synthetic buyer");
        var poor=Input();Purse(poor).Silver=0;Check(Amount(Plan(poor),"worker_food_bid")==0,"no own cash");
        var expensive=Input();Quote(expensive).Values.Numbers["unit_price"]=4;Check(Amount(Plan(expensive),"worker_food_bid")==0,"no credit or regional cash may replace own cash");
        var noQuote=Input();noQuote.Known.Clear();Check(Amount(Plan(noQuote),"worker_food_bid")==0,"no received seller willingness");
        var pending=Input();Quote(pending).Status="pending";Check(Amount(Plan(pending),"worker_food_bid")==0,"undelivered quote");
        var current=Input();Quote(current).ReceivedMonth=4;Check(Amount(Plan(current),"worker_food_bid")==0,"newly delivered quote waits a batch");
        var expired=Input();Quote(expired).Values.Numbers["valid_until"]=3;Check(Amount(Plan(expired),"worker_food_bid")==0,"expired quote");
        var extended=Input();Quote(extended).Values.Numbers["valid_until"]=99;Check(Amount(Plan(extended),"worker_food_bid")==0,"quote cannot extend its own official lifetime");
        var alien=Input();Quote(alien).Recipient="region:else";Check(Amount(Plan(alien),"worker_food_bid")==0,"another recipient's quote");
        var seller=Input();Quote(seller).Values.Text["seller"]="else";Check(Amount(Plan(seller),"worker_food_bid")==0,"another holder's grain");
        var buyer=Input();Quote(buyer).Values.Text["buyer"]="wage:else:textile_workers";Check(Amount(Plan(buyer),"worker_food_bid")==0,"another wage group");
        var empty=Input();Quote(empty).Values.Numbers["grain"]=0;Check(Amount(Plan(empty),"worker_food_bid")==0,"no quoted distributable surplus");
        var price=Input();Quote(price).Values.Numbers["unit_price"]=0;Check(Amount(Plan(price),"worker_food_bid")==0,"no free invented grain");
        var exit=Input();exit.Accounts["r"].MigrationOut=1;Purse(exit).Grain=1;
        Check(Amount(Plan(exit),"worker_food_bid")==0&&Amount(Plan(exit),"worker_food_use")==0,"uncertain remaining group gives zero, not an assigned migrant identity");
        var died=Input();died.Accounts["r"].Deaths=1;Check(Choice(Plan(died)).N("present_paid_workers_lower_bound")==0,"death bound is conservative rather than an immortal paid group");
        var cashOnly=Input();Purse(cashOnly).Text.Clear();Purse(cashOnly).Numbers.Clear();Check(Amount(Plan(cashOnly),"worker_food_bid")==0,"cash without actual wage authority is no food group");
        var future=Input();Purse(future).Numbers["last_wage_month"]=4;Reject<ArgumentException>(()=>Plan(future),"Invalid completed wage anchor.");
        var backwards=Input();Purse(backwards).Numbers["last_wage_deaths"]=1;Reject<ArgumentException>(()=>Plan(backwards),"Invalid completed wage anchor.");
        var futureRisk=Input();futureRisk.State.Rows["region/r"].Numbers["last_month"]=4;Reject<InvalidOperationException>(()=>Plan(futureRisk),"Wage livelihood: local food risk is not prior observed nature");
        var oldRisk=Input();oldRisk.State.Rows["region/r"].Numbers["hunger_shortfall"]=0;oldRisk.State.Rows["wage-choice/r"].Numbers["food_risk_month"]=1;oldRisk.State.Rows["wage-choice/r"].Numbers["food_risk_shortfall"]=2;
        Check(Amount(Plan(oldRisk),"worker_food_bid")==1,"a known risk can remain for at most three prior months");
        var stale=Input();stale.Month=5;stale.State.Rows["wage-choice/r"].Numbers["month"]=4;stale.State.Rows["wage-choice/r"].Numbers["food_risk_month"]=1;stale.State.Rows["wage-choice/r"].Numbers["food_risk_shortfall"]=2;stale.State.Rows["region/r"].Numbers["last_month"]=4;stale.State.Rows["region/r"].Numbers["hunger_shortfall"]=0;
        Check(Amount(Plan(stale),"worker_food_bid")==0,"risk does not become permanent demand");
        var stop=Input();stop.Options.Parameters["earned_livelihood"].Numbers["grain_purchase_enabled"]=0;Purse(stop).Grain=1;
        Check(Amount(Plan(stop),"worker_food_bid")==0&&Amount(Plan(stop),"worker_food_use")==1,"purchase switch cannot confiscate old real stock");
        var off=Input();off.Options.Parameters["earned_livelihood"].Numbers["enabled"]=0;
        Check(!Plan(off).Facts.Any(f=>f.Topic.StartsWith("worker_food",StringComparison.Ordinal)),"old wage-only mode unchanged");
        for(long money=0;money<5;money++)for(long stock=0;stock<4;stock++)
        {
            var i=Input();Purse(i).Silver=money;Purse(i).Grain=stock;var p=Plan(i);
            Check(Amount(p,"worker_food_bid")<=1&&Amount(p,"worker_food_bid")<=money,"one finite original-grain bid never overspends");
            Check(Amount(p,"worker_food_use")<=stock&&p.Regions["r"].Consumed==10,"old-stock intention preserves existing resident consumption");
        }
        var json=new JsonSerializerOptions{IncludeFields=true};
        Check(JsonSerializer.Serialize(Plan(Input()),json)==JsonSerializer.Serialize(Plan(Input()),json),"same frozen inputs replay the same intentions");
        Console.WriteLine("WorkerFoodChoiceChecks "+count+" assertions passed; detached domain intents, not World trade proof");
    }
}
