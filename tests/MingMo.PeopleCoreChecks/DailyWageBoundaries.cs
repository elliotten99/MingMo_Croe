using System;
using System.Reflection;
using MingMo.Core;

internal static class DailyWageBoundaries
{
    private static readonly MethodInfo Prepare=typeof(World).GetMethod("PrepareWageShare",
        BindingFlags.Static|BindingFlags.NonPublic)!;

    internal static void Run()
    {
        // These explicit synthetic quantities exercise the custody boundary
        // without injecting an invented trade into a production World.
        var region=new Account { Id="a",People=20 };
        var holder=new Account { Id="wage:a:textile_workers",Location="a", Grain=1 };
        holder.Text["worker_owned_food_basis"]="actual-purchase-test-fixture";
        holder.Text["worker_owned_food_pay_basis"]="paid-lot-test-fixture";
        holder.Numbers["worker_owned_food_pay_present"]=1;
        holder.Numbers["worker_owned_food_day"]=300;

        Verify(region,holder,300,1,0,0,"No food can arrive before the current month's ration commits");
        Verify(region,holder,301,0,0,1,"No anonymous need remains after existing coverage");
        holder.Grain=0;
        holder.Silver=1;
        Verify(region,holder,301,1,0,0,"Money or goods outside the holder's custody cannot feed anyone");
        holder.Grain=1;
        Verify(region,holder,301,1,1,1,"An evidenced own ration covers the same anonymous need even if the public bin is empty");
        region.MigrationOut=1;
        region.MigrationIn=1;
        Verify(region,holder,301,1,0,0,"Equal headcount after departure and replacement does not retain paid-group presence");
        region.MigrationOut=0;
        region.Deaths=1;
        region.Births=1;
        Verify(region,holder,301,1,0,0,"Births cannot replace deceased members of the paid group");
        region.Deaths=0;
        holder.Text.Remove("worker_owned_food_pay_basis");
        Verify(region,holder,301,1,0,0,"Held grain without a verified paid lot cannot claim a regional share");
        Console.WriteLine("7 bounded wage-ration custody assertions passed");
    }

    private static void Verify(Account region,Account holder,int day,long need,long used,long present,string basis)
    {
        var posting=Activator.CreateInstance(Prepare.GetParameters()[6].ParameterType);
        object[] call={region,holder,day,need,600L,600L,posting,0L};
        if((long)Prepare.Invoke(null,call)!=used || (long)call[7]!=present)
            throw new InvalidOperationException(basis);
    }
}
