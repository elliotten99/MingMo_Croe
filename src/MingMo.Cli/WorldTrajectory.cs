using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

namespace MingMo.Cli
{
    // Read-only projection of frozen macro batches. Full receipts remain accessible via --audit.
    internal static class WorldTrajectory
    {
        private static bool WageAccount(string id) =>
            id.StartsWith("wage:",StringComparison.Ordinal) || id.StartsWith("beneficiary/",StringComparison.Ordinal);

        private static object Employment(Batch batch,IDictionary<string,Account> closing)
        {
            // Settlement contains the regional all-in-one entry or separate trial
            // earnings and installments. Later installments never add work again.
            var journal=batch.Facts.TryGetValue("settlement",out var entries)?entries:new List<Fact>();
            var regional=journal.Where(f=>f.Topic=="private_wage_settled").ToArray();
            var earned=journal.Where(f=>f.Topic=="employment_earned").ToArray();
            var payments=journal.Where(f=>f.Topic=="employment_installment").ToArray();
            var decisions=batch.Facts.Values.SelectMany(rows=>rows)
                .Where(f=>f.Topic=="employment_food_choice" || f.Topic=="wage_group_food_decision").ToArray();
            var wallets=closing.Where(p=>p.Key.StartsWith("wage:",StringComparison.Ordinal)).ToDictionary(p=>p.Key,p=>new {
                opening_silver=batch.OpeningBalances.TryGetValue(p.Key,out var start)?start.Silver:0,
                closing_silver=p.Value.Silver});
            // OpeningBalances is taken just before monthly clearing, after
            // daily trial purchases. The following opening already includes
            // next month's trial purchases. Compare only regional wallets
            // across this boundary and use installment receipts for trials.
            long regionalSpent=journal.Where(f=>f.Topic=="worker_food_purchased").Sum(f=>f.N("silver"));
            long regionalReceived=checked(wallets.Values.Sum(w=>w.closing_silver-w.opening_silver)+regionalSpent);
            return new {
                regional_worked_hours=regional.Sum(f=>f.N("worked_hours")),
                trial_spinning_periods=earned.Sum(f=>f.N("worked_hours")),
                due_silver=regional.Concat(earned).Sum(f=>checked(f.N("unit_wage")*
                    f.N(f.S("pay_basis")=="piece"?"output_units":"worked_hours"))),
                paid_silver=regional.Concat(payments).Sum(f=>f.N("paid_silver")),
                received_silver=checked(regionalReceived+payments.Sum(f=>f.N("received_silver"))),
                food_spent_silver=checked(regionalSpent+decisions.Sum(f=>f.N("silver_spent"))),
                purchased_grain=checked(journal.Where(f=>f.Topic=="worker_food_purchased").Sum(f=>f.N("grain"))+
                    decisions.Sum(f=>f.N("grain_bought"))),
                eaten_grain=checked(journal.Where(f=>f.Topic=="worker_food_consumed").Sum(f=>f.N("grain"))+
                    decisions.Sum(f=>f.N("grain_eaten"))),
                food_choices=decisions.GroupBy(f=>f.S("choice",f.S("action"))).ToDictionary(g=>g.Key,g=>g.Count()),
                regional_wallets=wallets};
        }

        internal static object Read(World world, WorldOptions options)
        {
            var state=world.State;
            var opening=Geography.Create(options);
            var collector=opening.Regions.ToDictionary(p=>p.Key,p=>p.Value.Controller);
            var control=new Dictionary<string,string>(collector,StringComparer.Ordinal);
            var periods=new List<object>();
            foreach(var batch in state.Batches.Values)
            {
                foreach(var f in batch.Facts["polities"])
                {
                    if(f.Topic=="aggregate_collector_changed")collector[f.Subject]=f.S("polity");
                    if(f.Topic=="aggregate_administration_changed" || f.Topic=="aggregate_contested_control")
                        control[f.Subject]=f.S("polity");
                }
                var closing=state.Batches.TryGetValue(batch.Month+1,out var following)?following.OpeningBalances:state.Accounts;
                var privateBalances=opening.PrivateHolders.Keys.ToDictionary(id=>id,id=>closing[id].Silver);
                foreach (var holder in closing.Where(p=>WageAccount(p.Key)))
                    privateBalances[holder.Key]=holder.Value.Silver;
                var jurisdictions=opening.Regions.Keys.ToDictionary(id=>id,id=>
                {
                    var a=closing[id];var delta=batch.Regions[id];
                    return new {people=a.People,grain=a.Grain,silver=a.Silver,produced=a.Produced,consumed=a.Consumed,
                        supply=a.ProvisionConsumed,land_yield=delta.Produced,household_need=delta.Need,
                        sector_output=batch.Industry.TryGetValue(id,out var industry)?industry.SectorProduced:null,
                        sector_used=industry?.SectorUsed,sector_workers=industry?.SectorWorkers,
                        a.TaxRemitted,a.Births,a.Deaths,a.PublicWorks,a.PublicBacklog,a.Fiber,a.Yarn,a.Cloth,delta.WaterPercent,
                        household_consumed=delta.Consumed,migration_in=a.MigrationIn,migration_out=a.MigrationOut,
                        workers=delta.AbleWorkers,service_workers=delta.QualifiedServiceWorkers,
                        medicine_used=a.MedicineConsumed,a.SectorStock,control=control[id],collector=collector[id]};
                });
                var settlements=batch.SettledFlows.Select(id=>state.FlowPools[id])
                    .Select(p=>new {p.Id,p.Kind,p.Origin,p.Destination,p.Purpose,p.Authorization,
                        p.Grain,p.Silver,p.People,p.Fiber,p.Basis,p.StartMonth,p.DueMonth,p.SettledMonth,p.Load,p.Route}).ToArray();
                var reports=batch.ReachedStatistics.Select(id=>state.SignalPools[id]).Where(o=>
                    o.Topic=="muster_ready" || o.Topic=="service_performed" || o.Topic=="service_suspended" ||
                    o.Topic=="craft_report" || o.Topic=="diplomatic_reply" || o.Topic=="regional_crisis_assessment" ||
                    o.Topic=="regional_recovery_assessment" || o.Topic=="local_recovery_return" ||
                    o.Topic=="migration_host_response" || o.Topic=="relief_arrived" || o.Topic=="tax_arrived")
                    .Select(o=>new {o.Id,o.Topic,o.Source,o.Recipient,o.SourceMonth,o.ReceivedMonth,o.Values}).ToArray();
                periods.Add(new {period=batch.Month,year=batch.Year,season=batch.MonthOfYear,id=batch.Id,parent=batch.PreviousBatch,
                    input_hash=batch.InputHash,regions=jurisdictions,
                    treasury=opening.Polities.Keys.ToDictionary(id=>id,id=>closing["treasury:"+id].Silver),
                    private_holders=privateBalances,employment=Employment(batch,closing),
                    policies=batch.Policies,provisions=batch.Provisions,worked=batch.ServiceWorked,
                    actual_settlements=settlements,posted=batch.PostedFlows,received=reports,facts=batch.Facts});
            }
            return new {view="world_trajectory",world_baseline=Game.ReadBaseline(options),options,
                seed=options.Seed,start_year=options.StartYear,historical_pressure=options.Shock,
                condition_history=options.HistoryEnabled,details=options.Details,rules_sha=SourceIdentity.Sha256,day=state.Day,
                state_sha256=world.StateHash(),conservation=world.Conservation().Numbers,periods};
        }
    }
}
