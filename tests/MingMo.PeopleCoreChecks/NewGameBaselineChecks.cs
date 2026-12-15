using System;
using MingMo.Core;

internal static class NewGameBaselineChecks
{
    internal static void Run()
    {
        var requested=new WorldOptions { StartYear=1644,Seed=0,HistoryEnabled=false };
        var original=Game.Open(requested);
        var legacy=Game.OpenNew(requested,Game.LegacyBaseline);
        var current=Game.OpenNew(requested);
        Require(requested.Parameters.Count==0 && original.Save()==legacy.Save(),"Baseline processing changed caller options or original legacy format.");
        var persisted=WorldSave.ReadOptions(current.Save());
        Require(Game.ReadBaseline(WorldSave.ReadOptions(legacy.Save()))==Game.LegacyBaseline &&
            Game.ReadBaseline(persisted)==Game.CurrentBaseline,"The actual opening baseline is missing from the saved options.");
        Require(persisted.Parameters[World.DailyHouseholdFoodOption].N("enabled")==1 &&
            persisted.Parameters["private_employment"].N("enabled")==1 &&
            persisted.Parameters["earned_livelihood"].N("enabled")==1 &&
            persisted.Parameters["earned_livelihood"].N("worker_group_delivery_enabled")==1 &&
            !persisted.Parameters.ContainsKey(World.DailyPhaseCheckpointOption) &&
            !persisted.Parameters.ContainsKey("regional_office"),"New profile omitted verified rules or enabled another domain.");
        Require(Game.OpenNew(persisted).Save()==current.Save(),"Profile normalization is not idempotent.");

        foreach(int day in new[]{1,2,29,30,45})
        {
            current.AdvanceTo(day);
            legacy.AdvanceTo(day);
            var daily=current.ReadDailyHouseholdRation("jianghuai");
            Require(daily.N("day")==day && legacy.ReadDailyHouseholdRation("jianghuai")==null &&
                current.State.Month==day/30 && legacy.State.Month==day/30,"The public new and legacy clocks differ outside their contract.");
        }
        Require(current.State.Batches[1].Regions["jianghuai"].Consumed>0 &&
            Game.Restore(current.Save()).Save()==current.Save() &&
            Game.Restore(legacy.Save()).Save()==legacy.Save(),"The committed original month, saved profile, or legacy replay did not survive.");

        requested.Parameters["private_employment"]=new Record { Numbers={ ["enabled"]=0 } };
        var counterfactual=Game.PrepareNewOptions(requested);
        Require(counterfactual.Parameters["private_employment"].N("enabled")==0 &&
            counterfactual.Parameters["earned_livelihood"].N("enabled")==0,"The new default overwrote an explicit no-work counterfactual.");
        Game.OpenNew(requested);
        try { Game.OpenNew(requested,"unknown"); }
        catch(ArgumentException)
        {
            Console.WriteLine("New default daily-livelihood-v1 and explicit monthly legacy verified D1/2/29/30/45 on the same opening.");
            return;
        }
        throw new InvalidOperationException("An undefined new-game profile was accepted.");
    }

    private static void Require(bool value,string message)
    {
        if(!value)throw new InvalidOperationException(message);
    }
}
