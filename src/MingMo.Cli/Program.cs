using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using MingMo.Core;
using MingMo.Core.Spatial;

namespace MingMo.Cli
{
    internal static class Program
    {
        static int Main(string[] args)
        {
            Console.OutputEncoding=new UTF8Encoding(false);
            try { return Run(args); }
            catch (Exception e) { Console.Error.WriteLine(e.Message); return 2; }
        }

        static int Run(string[] args)
        {
            if(args.Length>0 && args[0]=="--upgrade-geography")
            {
                if(args.Length!=4 || args[2]!="--save")
                    throw new ArgumentException("Use --upgrade-geography OLD --save NEW");
                string target=Path.GetFullPath(args[3]);
                if(File.Exists(target))throw new IOException("Upgrade destination already exists");
                var upgraded=Game.UpgradeGeography(File.ReadAllText(args[1]),out _,out var proof);
                string temp=Path.Combine(Path.GetDirectoryName(target),Guid.NewGuid().ToString("N")+".tmp");
                try
                {
                    WorldSave.SaveAtomic(upgraded,temp);
                    File.Move(temp,target);
                }
                finally { if(File.Exists(temp)) File.Delete(temp); }
                Print(new {receipt=proof});
                return 0;
            }
            int closeMonth=0;
            var options=new WorldOptions();
            string load=null, save=null, actor=null, phase=null, phaseBase=null, worldBaseline=Game.CurrentBaseline;
            int day=90;
            bool daySet=false,clock=false,worldInput=false,whole=false,explicitBaseline=false,journal=false;
            long? second=null;
            long asOf=0;
            string query=null, origin=null, destination=null;
            int lonE5=0,latE5=0;
            bool sampleMigrantSkills=false, localCrowdingHousing=false, marginalLocalWorks=false, reviewUncommittedGranary=false, reconfirmExpiredProject=false, reviewMaterialWindow=false;
            bool newOptions=false, provenance=false, audit=false, trajectory=false, contentPack=false, dailyPhaseCheckpoints=false;
            string evidenceRegion=null, recallTopic="";
            int? recallMonth=null;
            if (args.Length==2 && args[0]=="--inspect-legacy")
            {
                Print(LegacyInspection.Read(args[1]));
                return 0;
            }
            for (int i=0;i<args.Length;i++)
            {
                string flag=args[i];
                string Next()
                {
                    if (++i>=args.Length) throw new ArgumentException("Missing value after "+flag);
                    return args[i];
                }
                switch(flag)
                {
                    case "--seed": options.Seed=long.Parse(Next(),CultureInfo.InvariantCulture);newOptions=true;break;
                    case "--start-year": options.StartYear=int.Parse(Next(),CultureInfo.InvariantCulture);newOptions=true;break;
                    case "--opening-profile": options.Profile=Next();newOptions=true;break;
                    case "--world-baseline":
                        if(explicitBaseline)throw new ArgumentException("Select one world baseline.");
                        explicitBaseline=true;worldBaseline=Next();newOptions=true;break;
                    case "--whole": whole=true;newOptions=true;break;
                    case "--daily-household-food":
                        options.Parameters[World.DailyHouseholdFoodOption]=new Record();
                        options.Parameters[World.DailyHouseholdFoodOption].Numbers["enabled"]=1;
                        newOptions=true;break;
                    case "--daily-phase-checkpoints":
                        options.Parameters[World.DailyPhaseCheckpointOption]=new Record();
                        options.Parameters[World.DailyPhaseCheckpointOption].Numbers["enabled"]=1;
                        dailyPhaseCheckpoints=true;newOptions=true;break;
                    case "--production-attribution":
                        if (!options.Parameters.TryGetValue("earned_livelihood", out var attribution))
                            options.Parameters.Add("earned_livelihood", attribution = new Record());
                        attribution.Numbers["production_attribution_enabled"] = 1;
                        goto case "--earned-livelihood";
                    case "--worker-group-delivery":
                        if (!options.Parameters.TryGetValue("earned_livelihood", out var groupDelivery))
                            options.Parameters.Add("earned_livelihood", groupDelivery = new Record());
                        groupDelivery.Numbers["worker_group_delivery_enabled"] = 1;
                        newOptions=true;
                        // Reuse the existing earned-livelihood -> private-employment option chain.
                        goto case "--earned-livelihood";
                    case "--earned-livelihood":
                        if (!options.Parameters.TryGetValue("earned_livelihood", out var business))
                            options.Parameters.Add("earned_livelihood", business = new Record());
                        business.Numbers["enabled"] = 1;
                        goto case "--private-employment";
                    case "--without-wage-food":
                        if (!options.Parameters.TryGetValue("earned_livelihood", out var purchases))
                            options.Parameters.Add("earned_livelihood", purchases = new Record());
                        purchases.Numbers["grain_purchase_enabled"] = 0;
                        newOptions = true;
                        break;
                    case "--private-employment":
                        if (!options.Parameters.TryGetValue("private_employment", out var hiring))
                            options.Parameters.Add("private_employment", hiring = new Record());
                        hiring.Numbers["enabled"] = 1;
                        newOptions = true;
                        break;
                    case "--stop-new-paid-work":
                        string place = Next();
                        int firstMonth = int.Parse(Next(), CultureInfo.InvariantCulture);
                        if (string.IsNullOrWhiteSpace(place) || firstMonth < 1)
                            throw new ArgumentException("A hiring restriction needs a region and positive first month.");
                        if (!options.Parameters.TryGetValue("private_employment", out var restrictions))
                            options.Parameters.Add("private_employment", restrictions = new Record());
                        restrictions.Numbers.Add("stop_new/" + place, firstMonth);
                        newOptions = true;
                        break;
                    case "--transport-known-qualifications":
                        options.Parameters["qualification_transport"] = new Record();
                        options.Parameters["qualification_transport"].Numbers["enabled"] = 1;
                        newOptions = true;
                        break;
                    case "--sample-migrant-skills":
                        sampleMigrantSkills=true;newOptions=true;break;
                    case "--population-composition":
                        options.Parameters.Add("population_composition",CompositionInput.Read(Next()));newOptions=true;break;
                    case "--review-uncommitted-granary":
                        reviewUncommittedGranary=true;newOptions=true;break;
                    case "--marginal-local-works":
                        marginalLocalWorks=true;newOptions=true;break;
                    case "--local-crowding-housing":
                        localCrowdingHousing=true;newOptions=true;break;
                    case "--review-material-window":
                        reviewMaterialWindow=true;newOptions=true;break;
                    case "--reconfirm-expired-project":
                        reconfirmExpiredProject=true;newOptions=true;break;
                    case "--building-assets":
                        options.Parameters["building_assets"]=new Record();
                        options.Parameters["building_assets"].Numbers["enabled"]=1;newOptions=true;break;
                    case "--repair-mode":
                        string repairMode=Next();
                        if(repairMode!="purchase" && repairMode!="gift" && repairMode!="refuse")
                            throw new ArgumentException("Repair mode must be purchase, gift or refuse.");
                        if(!options.Parameters.TryGetValue("repair_procurement",out var material))options.Parameters["repair_procurement"]=material=new Record();
                        material.Numbers["enabled"]=1;material.Text["mode"]=repairMode;newOptions=true;break;
                    case "--no-repair-funding":
                        if(!options.Parameters.TryGetValue("repair_procurement",out var payment))options.Parameters["repair_procurement"]=payment=new Record();
                        payment.Numbers["funding_enabled"]=0;newOptions=true;break;
                    case "--without-local-shelter-feedback":
                    case "--without-housing-uptake":
                        string domain=flag=="--without-local-shelter-feedback"?"local_recovery":"economy";
                        if(!options.Parameters.TryGetValue(domain,out var housing))
                            options.Parameters[domain]=housing=new Record();
                        housing.Numbers["shelter_feedback_enabled"]=0;newOptions=true;break;
                    case "--outcome-feedback":
                    case "--without-cabinet-receipt-order":
                        if(!options.Parameters.TryGetValue("outcome_feedback",out var feedback))
                            options.Parameters["outcome_feedback"]=feedback=new Record();
                        if(flag=="--outcome-feedback")feedback.Numbers["enabled"]=1;
                        else feedback.Numbers["cabinet_receipt_order"]=0;
                        newOptions=true;break;
                    case "--cabinet-opportunities":
                        options.Parameters["cabinet_opportunity"]=new Record();
                        options.Parameters["cabinet_opportunity"].Numbers["enabled"]=1;newOptions=true;break;
                    case "--no-history": options.HistoryEnabled=false;newOptions=true;break;
                    case "--no-market-register":
                        if(!options.Parameters.TryGetValue("economy",out var market))options.Parameters.Add("economy",market=new Record());
                        market.Numbers["market_register_review_enabled"]=0;newOptions=true;break;
                    case "--no-mutual-refusal":
                        if(!options.Parameters.TryGetValue("local_recovery",out var local))options.Parameters.Add("local_recovery",local=new Record());
                        local.Numbers["mutual_refusal_enabled"]=0;newOptions=true;break;
                    case "--no-diplomacy":
                        var diplomacy=new Record(); diplomacy.Numbers["negotiation_enabled"]=0;
                        options.Parameters.Add("diplomacy",diplomacy);newOptions=true;break;
                    case "--no-local-recovery":
                        if(!options.Parameters.TryGetValue("local_recovery",out var recovery))options.Parameters.Add("local_recovery",recovery=new Record());
                        recovery.Numbers["service_enabled"]=0;newOptions=true;break;
                    case "--recall-month": recallMonth=int.Parse(Next(),CultureInfo.InvariantCulture);break;
                    case "--topic": recallTopic=Next();break;
                    case "--no-strategic-provision":
                        var strategic=new Record(); strategic.Numbers["provision_enabled"]=0;
                        options.Parameters.Add("strategic",strategic); newOptions=true; break;
                    case "--no-bast-spinning":
                        var spinning=new Record(); spinning.Numbers["bast_spinning_enabled"]=0;
                        options.Parameters.Add("nonfarm",spinning); newOptions=true; break;
                    case "--no-register-funding":
                    case "--no-register-certification":
                        if(!options.Parameters.TryGetValue("regional_office",out var registration))
                            options.Parameters.Add("regional_office",registration=new Record());
                        registration.Numbers[flag=="--no-register-funding"?"funding_enabled":"certification_enabled"]=0;
                        newOptions=true; break;
                    case "--no-fiber-harvest":
                        string rawRegion=Next();
                        var restriction=new Record(); restriction.Numbers["harvest_capacity"]=0;
                        options.Parameters.Add("nonfarm/raw/"+rawRegion,restriction); newOptions=true; break;
                    case "--evidence-region": evidenceRegion=Next();break;
                    case "--no-civil-execution":
                        var justice=new Record(); justice.Numbers["execution_enabled"]=0;
                        options.Parameters.Add("justice",justice); newOptions=true; break;
                    case "--without-clerical-collection":
                        if (!options.Parameters.TryGetValue("economy", out var employment))
                            options.Parameters.Add("economy", employment = new Record());
                        employment.Numbers["clerical_collection_enabled"] = 0;
                        newOptions = true;
                        break;
                    case "--no-private-credit":
                        if(!options.Parameters.TryGetValue("economy",out var credit))options.Parameters.Add("economy",credit=new Record());
                        credit.Numbers["private_credit_enabled"]=0; newOptions=true; break;
                    case "--without-history-input":
                        var constituent=Next();
                        if (string.IsNullOrWhiteSpace(constituent))throw new ArgumentException("A historical input ID is required.");
                        var selection=new Record();selection.Numbers["enabled"]=0;
                        options.Parameters.Add("history_input/"+constituent,selection);newOptions=true;break;
                    case "--historical-pressure": options.Shock=true;newOptions=true;break;
                    case "--no-relief": options.Relief=false;newOptions=true;break;
                    case "--close-corridor-window":
                        string corridor = Next();
                        var closure = new Record();
                        closure.Numbers["first_month"] = int.Parse(Next(), CultureInfo.InvariantCulture);
                        closure.Numbers["last_month"] = int.Parse(Next(), CultureInfo.InvariantCulture);
                        options.Parameters.Add("corridor_closure/" + corridor, closure);
                        newOptions = true;
                        break;
                    case "--close-corridor":
                        string a=Next(), b=Next();
                        options.BlockedRoutes.Add(a+">"+b);options.BlockedRoutes.Add(b+">"+a);newOptions=true;break;
                    case "--day": day=int.Parse(Next(),CultureInfo.InvariantCulture);daySet=true;break;
                    case "--districts":
                    case "--district-close":
                    case "--map":
                    case "--place-history":
                    case "--admin":
                    case "--admin-transport":
                    case "--transport-evidence":
                    case "--region-route":
                    case "--site-route":
                    case "--terrain-e5":
                        if(query!=null)throw new ArgumentException("Select a single map query.");
                        query=flag;clock=true;
                        if(flag=="--place-history" || flag=="--admin")asOf=long.Parse(Next(),NumberStyles.None,CultureInfo.InvariantCulture);
                        if(flag=="--admin" || flag=="--admin-transport")origin=Next();
                        if(flag=="--transport-evidence"){origin=Next();destination=Next();}
                        if(flag=="--district-close")closeMonth=int.Parse(Next(),NumberStyles.None,CultureInfo.InvariantCulture);
                        if(flag=="--terrain-e5")
                        {
                            lonE5=int.Parse(Next(),CultureInfo.InvariantCulture);
                            latE5=int.Parse(Next(),CultureInfo.InvariantCulture);
                        }
                        if(flag=="--region-route" || flag=="--site-route"){origin=Next();destination=Next();}
                        break;
                    case "--clock": clock=true;break;
                    case "--journal": clock=true;journal=true;break;
                    case "--at":
                    case "--at-second":
                        if(second.HasValue)throw new ArgumentException("Specify one absolute time.");
                        second=flag=="--at"?WorldTimeInput.Parse(Next(),Next()):long.Parse(Next(),CultureInfo.InvariantCulture);
                        clock=true;break;
                    case "--world-input": WorldTimeInput.Load(Next(),options);worldInput=true;newOptions=true;break;
                    case "--phase": phase=Next();break;
                    case "--phase-base": phaseBase=Next();break;
                    case "--load": load=Next();break;
                    case "--save": save=Next();break;
                    case "--actor": actor=Next();break;
                    case "--trajectory": trajectory=true;break;
                    case "--content-pack": contentPack=true;break;
                    case "--provenance": provenance=true;break;
                    case "--audit": audit=true;break;
                    case "--help":
                        Console.WriteLine("MingMo.Cli [--production-attribution --seed N --start-year Y --opening-profile standard|jianghuai_limited_water|jianghuai_shallow_storage --historical-pressure --without-history-input ID --no-fiber-harvest REGION --no-bast-spinning --no-local-recovery --no-mutual-refusal --no-market-register --no-diplomacy --no-strategic-provision --no-register-funding --no-register-certification --no-civil-execution --no-private-credit --without-clerical-collection --no-history --cabinet-opportunities --outcome-feedback --without-cabinet-receipt-order --without-local-shelter-feedback --without-housing-uptake --building-assets --local-crowding-housing --marginal-local-works --review-uncommitted-granary --reconfirm-expired-project --review-material-window --population-composition FILE --sample-migrant-skills --transport-known-qualifications --private-employment --earned-livelihood --without-wage-food --stop-new-paid-work REGION FIRST_MONTH --repair-mode purchase|gift|refuse --no-repair-funding --no-relief --close-corridor A B --close-corridor-window ID FIRST_MONTH LAST_MONTH] [--load FILE] [--day N] [--save FILE] [--actor ADDRESS [--recall-month MONTH --topic TOPIC] | --trajectory | --audit | --provenance | --content-pack | --evidence-region REGION]");
                        Console.WriteLine("Food options: --daily-household-food settles household rations by day; --worker-group-delivery accounts for grain delivered to eligible worker groups and enables --earned-livelihood and --private-employment. Both options may be enabled together.");
                        Console.WriteLine("Daily phase checkpoints: combine --daily-phase-checkpoints with --daily-household-food; --worker-group-delivery may also be enabled. Use --phase P1|P2 and optional --phase-base TOKEN; P2 resumes a P1 checkpoint.");
                        Console.WriteLine("New games default to daily-livelihood-v1. Also available: daily-qualification-v2, daily-employment-v3, monthly-legacy, daily-world-v5.");
                        Console.WriteLine("daily-world-v5: --clock [--day N | --at DAY HH:MM:SS | --at-second SECONDS] [--world-input FILE]. Day 1 begins at elapsed second 0. Day N closes at N*86400.");
                        Console.WriteLine("--whole selects daily-world-v5 and links buildings, repair, income, mobility and government feedback.");
                        Console.WriteLine("--map | --place-history ELAPSED_SECONDS | --region-route FROM TO | --site-route FROM TO | --terrain-e5 LON LAT. Backend data only. --whole uses geographic itinerary timing.");
                        Console.WriteLine("--districts | --district-close MONTH    Observer settlement groups and closed ledgers.");
                        Console.WriteLine("--upgrade-geography OLD --save NEW    Import compatible pre-district V5 archives into a new file.");
                        Console.WriteLine("--admin-transport QUERY    Current atlas segments and directed visits for administrative mentions. Synthetic, observer only.");
                        Console.WriteLine("--transport-evidence INDEX QUERY    Private historical evidence by record ID, label:TEXT or admin/ID.");
                        Console.WriteLine("--admin ELAPSED_SECONDS QUERY | ID, path, name, site/ID, region/ID or level:, status:, parent:, children:, effective-parent:, effective-children: followed by a value.");
                        Console.WriteLine("--journal includes daily receipts for all newly closed days on the world clock.");
                        Console.WriteLine("A clock read without a target leaves time unchanged. --save and --load also work inside a day.");
                        return 0;
                    default: throw new ArgumentException("Unknown option "+flag);
                }
            }
            if (load!=null && newOptions) throw new ArgumentException("An existing save fixes its opening options.");
            if(whole)
            {
                if(explicitBaseline && worldBaseline!=Game.WorldBaseline)
                    throw new ArgumentException("--whole is only compatible with daily-world-v5.");
                worldBaseline=Game.WorldBaseline;
            }
            if((clock||worldInput) && load==null && worldBaseline!=Game.WorldBaseline)
                throw new ArgumentException("This command requires --world-baseline daily-world-v5.");
            if(query!=null && journal)throw new ArgumentException("Map and journal are separate research scopes.");
            if(clock && (phase!=null || phaseBase!=null || actor!=null || trajectory || audit || provenance || contentPack ||
                evidenceRegion!=null || daySet && second.HasValue || second<0))
                throw new ArgumentException("A clock read takes one time and is separate from phase and participant commands.");
            if (load==null) options=whole ? MingMo.Core.Continuity.WholeWorld.Prepare(options)
                : Game.PrepareNewOptions(options,worldBaseline);
            if (phaseBase!=null && phase==null)
                throw new ArgumentException("--phase-base requires --phase P1|P2.");
            if (phase!=null && ((phase!="P1" && phase!="P2") || day<1 || trajectory || audit || provenance || actor!=null || contentPack || evidenceRegion!=null))
                throw new ArgumentException("A phase command needs a positive day, P1 or P2, and no research or participant view.");
            if (phase=="P2" && load==null)
                throw new ArgumentException("P2 requires a native checkpoint from P1.");
            if (phase!=null && load==null && worldBaseline!=Game.WorldBaseline && (!dailyPhaseCheckpoints ||
                !options.Parameters.TryGetValue(World.DailyHouseholdFoodOption,out var phaseFood) || phaseFood.N("enabled")!=1))
                throw new ArgumentException("Opening a phase checkpoint requires --daily-household-food and --daily-phase-checkpoints.");
            if((recallMonth.HasValue && actor==null) || (recallTopic.Length>0 && !recallMonth.HasValue))
                throw new ArgumentException("Actor recall needs --actor ADDRESS and --recall-month MONTH.");
            if (options.Parameters.TryGetValue("earned_livelihood", out var livelihood) && livelihood.N("enabled") != 1)
                throw new ArgumentException("--without-wage-food requires --earned-livelihood.");
            if (options.Parameters.TryGetValue("private_employment", out var wageOptions))
            {
                if (wageOptions.N("enabled") != 1)
                    throw new ArgumentException("--stop-new-paid-work requires --private-employment.");
                var places = wageOptions.Numbers.Keys.Where(k => k.StartsWith("stop_new/", StringComparison.Ordinal)).ToArray();
                if (places.Length > 0)
                {
                    var map = Geography.Create(options).Regions;
                    if (places.Any(k => !map.ContainsKey(k.Substring("stop_new/".Length))))
                        throw new ArgumentException("Unknown region for hiring restriction.");
                }
            }
            if (localCrowdingHousing)
            {
                if (!options.Parameters.TryGetValue("building_assets",out var assets))
                    throw new ArgumentException("--local-crowding-housing requires --building-assets.");
                assets.Numbers["local_crowding_new_build"]=1;
            }
            if (marginalLocalWorks)
            {
                if (!localCrowdingHousing)
                    throw new ArgumentException("--marginal-local-works requires --local-crowding-housing.");
                options.Parameters["building_assets"].Numbers["marginal_local_use"]=1;
            }
            if (reviewUncommittedGranary)
            {
                if (!marginalLocalWorks)
                    throw new ArgumentException("--review-uncommitted-granary requires --marginal-local-works.");
                options.Parameters["building_assets"].Numbers["defer_uncommitted_granary"]=1;
            }
            if (reconfirmExpiredProject)
            {
                if (!options.Parameters.TryGetValue("building_assets",out var assets) ||
                    !options.Parameters.TryGetValue("repair_procurement",out var procurement) || procurement.N("enabled")!=1)
                    throw new ArgumentException("--reconfirm-expired-project requires --building-assets and --repair-mode.");
                assets.Numbers["reconfirm_expired_project"]=1;
            }
            if (reviewMaterialWindow)
            {
                if (!options.Parameters.TryGetValue("repair_procurement",out var market) || market.N("enabled")!=1)
                    throw new ArgumentException("--review-material-window requires --repair-mode.");
                market.Numbers["material_market_feedback"]=1;
            }
            if (sampleMigrantSkills)
            {
                if (!options.Parameters.TryGetValue("population_composition", out var composition))
                    throw new ArgumentException("--sample-migrant-skills requires an explicit regional composition.");
                composition.Numbers["systematic_migration_sampling"] = 1;
            }
            int views=(actor!=null?1:0)+(trajectory?1:0)+(audit?1:0)+(provenance?1:0)+
                (evidenceRegion!=null?1:0)+(contentPack?1:0);
            if(views>1)throw new ArgumentException("Select exactly one research, audit, trajectory or participant view.");
            if(contentPack)
            {
                if(load!=null || actor!=null || save!=null || audit || provenance || evidenceRegion!=null)
                    throw new ArgumentException("Content research uses an opening, without a save or actor view.");
                Print(new { rules_source=SourceIdentity.Sha256, world_baseline=Game.ReadBaseline(options), options,
                    opening=Geography.Create(options) });
                return 0;
            }
            World world;
            if (load!=null)
            {
                string text=File.ReadAllText(load);
                world=Game.Restore(text,out options);
                worldBaseline=Game.ReadBaseline(options);
            }
            else world=Game.OpenNew(options,worldBaseline);
            if(phase!=null)
            {
                if(load==null) world.AdvanceTo(day-1);
                var receipt=world.CommitDayPhase(day,phase,phaseBase??world.DayPhaseToken());
                if(save!=null) SaveFile(save,world,worldBaseline);
                var committed=world.State;
                var accountTotals=committed.Accounts.Where(p=>committed.Jurisdictions.ContainsKey(p.Key))
                    .ToDictionary(p=>p.Key,p=>new {grain=p.Value.Grain,silver=p.Value.Silver,people=p.Value.People,consumed=p.Value.Consumed});
                Print(new {world_baseline=Game.ReadBaseline(options),options,receipt,completed_day=world.Day,open_day=world.OpenDayPhase,
                    next_phase_token=world.DayPhaseToken(),state_sha256=world.StateHash(),accounts=accountTotals,
                    conservation=world.Conservation().Numbers,save_format=worldBaseline==Game.WorldBaseline?"MINGMODAY3":"MINGMODAY2"});
                return 0;
            }
            if(clock)
            {
                if(worldBaseline!=Game.WorldBaseline)throw new ArgumentException("The save has no continuous clock.");
                IReadOnlyList<Record> entries=null;
                if(journal)entries=world.AdvanceWithReceipts(second??(daySet ? (long)day*World.SecondsPerDay : world.ElapsedSeconds));
                else if(second.HasValue)world.AdvanceToSecond(second.Value);
                else if(daySet)world.AdvanceTo(day);
                if(query!=null)
                {
                    object data=query switch
                    {
                        "--districts"=>world.ReadSettlementMap().Rows,
                        "--district-close"=>world.ReadDistrictClose(closeMonth).Rows,
                        "--map"=>world.ReadAdministrativeMap().Rows,
                        "--admin"=>world.ReadAdministration(asOf,origin).Rows,
                        "--admin-transport"=>world.ReadAdministrativeTransport(origin).Rows,
                        "--transport-evidence"=>world.ReadTransportEvidence(HistoricalTransport.Load(origin),destination).Rows,
                        "--place-history"=>world.ReadAdministrativeHistory(asOf).Rows,
                        "--region-route"=>world.ReadMapRoute(origin,destination),
                        "--site-route"=>world.ReadSiteRoute(origin,destination),
                        "--terrain-e5"=>MingMo.Core.Spatial.TerrainGrid.Read(lonE5,latE5),
                        _=>throw new ArgumentException("Unknown map query")
                    };
                    if(save!=null && query=="--transport-evidence")
                    {
                        // Publish only to a new path. Never replace the evidence file or an input save.
                        string target=Path.GetFullPath(save);
                        string temporary=Path.Combine(Path.GetDirectoryName(target),Guid.NewGuid().ToString("N")+".tmp");
                        try
                        {
                            WorldSave.SaveAtomic(world,temporary);
                            File.Move(temporary,target);
                        }
                        finally { if(File.Exists(temporary))File.Delete(temporary); }
                    }
                    else if(save!=null)SaveFile(save,world,worldBaseline);
                    Print(new {world_baseline=worldBaseline,source=SourceIdentity.Sha256,scope=query.Substring(2),
                        now=world.ElapsedSeconds,closed_day=world.Day,state_sha256=world.StateHash(),data});
                    return 0;
                }
                var view=world.ReadWorldTime();
                if(save!=null)SaveFile(save,world,worldBaseline);
                if(journal)
                    Print(new {world_baseline=worldBaseline,source=SourceIdentity.Sha256,
                        now=world.ElapsedSeconds,closed_day=world.Day,open_day=world.OpenDayPhase,
                        state_sha256=world.StateHash(),totals=world.Conservation().Numbers,timeline=view.Rows,journal=entries});
                else Print(new {world_baseline=worldBaseline,source=SourceIdentity.Sha256,
                    now=world.ElapsedSeconds,closed_day=world.Day,open_day=world.OpenDayPhase,
                    state_sha256=world.StateHash(),totals=world.Conservation().Numbers,timeline=view.Rows});
                return 0;
            }
            world.AdvanceTo(day);
            if (save!=null) SaveFile(save,world,worldBaseline);
            if(recallMonth.HasValue) Print(new {view="actor_recall",actor,as_of=recallMonth,records=world.Recall(actor,recallMonth.Value,recallTopic)});
            else if (actor!=null) Print(world.View(actor));
            else if (trajectory) Print(WorldTrajectory.Read(world,options));
            else if (evidenceRegion!=null)
            {
                var o=Geography.Create(options);
                Print(OpeningEvidence.Query(o,evidenceRegion,o.StartYear));
            }
            else if (provenance)
            {
                var o=Geography.Create(options);
                Print(new {world_baseline=Game.ReadBaseline(options),options,
                    o.Version,o.StartYear,o.StartMonth,o.Profile,o.Metadata,o.HistoryTemplates,o.Evidence});
            }
            else
            {
                var s=world.State;
                var totals=world.Conservation();
                var areas=s.Accounts.Where(p=>s.Jurisdictions.ContainsKey(p.Key))
                  .ToDictionary(p=>p.Key,p=>new {people=p.Value.People,grain=p.Value.Grain,silver=p.Value.Silver,
                      working_capital=p.Value.WorkingCapital,fiber=p.Value.Fiber,yarn=p.Value.Yarn,cloth=p.Value.Cloth,fiber_produced=p.Value.FiberProduced,
                      fiber_used=p.Value.FiberUsed,bast_fiber=p.Value.BastFiber,sector_stocks=p.Value.SectorStock,
                      supplied_food=p.Value.IndustryFoodProduced,provision_consumed=p.Value.ProvisionConsumed,
                      medicine_in_care=p.Value.CareMedicine,medicine_consumed=p.Value.MedicineConsumed,
                      bast_fiber_used=p.Value.BastFiberUsed,bast_fiber_produced=p.Value.BastFiberProduced,yarn_produced=p.Value.YarnProduced,yarn_used=p.Value.YarnUsed,
                      cloth_produced=p.Value.ClothProduced,cloth_used=p.Value.ClothUsed,
                      produced=p.Value.Produced,consumed=p.Value.Consumed,migration_in=p.Value.MigrationIn,migration_out=p.Value.MigrationOut,
                      collector=s.Jurisdictions[p.Key].Collector,controller=s.Jurisdictions[p.Key].Controller,legal_polity=s.Jurisdictions[p.Key].LegalPolity});
                var treasuries=s.Accounts.Where(p=>p.Key.StartsWith("treasury:",StringComparison.Ordinal)).ToDictionary(p=>p.Key.Substring(9),p=>p.Value.Silver);
                var privateHolders=s.Accounts.Where(p=>!s.Jurisdictions.ContainsKey(p.Key) && !p.Key.StartsWith("treasury:",StringComparison.Ordinal))
                    .ToDictionary(p=>p.Key,p=>new {region=p.Value.Location,silver=p.Value.Silver});
                object evidence=null;
                if (audit)
                    evidence=new {s.Batches,s.Domains,s.FlowPools,s.SignalPools,s.Known,s.AdminBonus,s.CapacityBonus,s.Credits,s.RentClaims,s.AwardDebits,s.Assets,s.AssetProjects,s.AssetExposures,s.AssetFundingUsed};
                Print(new {world_baseline=Game.ReadBaseline(options),options,day=s.Day,month=s.Month,seed=options.Seed,start_year=options.StartYear,details=options.Details,
                    regions=areas,treasuries,private_holders=privateHolders,state_sha256=world.StateHash(),conservation=totals.Numbers,
                    settled=s.FlowPools.Values.Where(p=>p.Status=="settled").GroupBy(p=>p.Kind)
                        .ToDictionary(g=>g.Key,g=>new {cohorts=g.Count(),grain=g.Sum(p=>p.Grain),silver=g.Sum(p=>p.Silver),fiber=g.Sum(p=>p.Fiber),people=g.Sum(p=>p.People)}),
                    in_transit=s.FlowPools.Values.Count(p=>p.Status=="in_transit"),audit=evidence});
            }
            return 0;
        }

        static void Print(object value) => Console.WriteLine(JsonSerializer.Serialize(value,
            new JsonSerializerOptions { IncludeFields=true }));
        static void SaveFile(string name,World world,string profile)
        {
            if(profile==Game.WorldBaseline){WorldSave.SaveAtomic(world,name);return;}
            string content=world.Save();
            string destination=Path.GetFullPath(name);
            string temp=Path.Combine(Path.GetDirectoryName(destination),".mingmo-"+Guid.NewGuid().ToString("N")+".tmp");
            try
            {
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    byte[] bytes=new UTF8Encoding(false).GetBytes(content);
                    stream.Write(bytes);stream.Flush(true);
                }
                File.Move(temp,destination,true);
            }
            finally { if(File.Exists(temp)) File.Delete(temp); }
        }
    }
}
