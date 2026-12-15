using MingMo.Core;

internal static class Program
{
    const int Day=World.SecondsPerDay;
    const string River="songjiang", Mine="shanxi", Wood="middle_yangtze", Herd="nanjing", Herbs="southeast", Works="liaodong";

    static void Check(bool condition,string message)
    {
        if(!condition)throw new InvalidOperationException(message);
    }

    static Record Source(World w,string id)
    {
        Check(w.ReadWorldTime().Rows.TryGetValue("resource/"+id,out var record),"Missing elapsed ecology at "+id);
        return record;
    }

    static long Made(World w,int month,string id,string good) =>
        w.State.Batches[month].Industry[id].SectorProduced.GetValueOrDefault(good);

    static void Ordinary()
    {
        var world=Game.OpenNew(new WorldOptions(),Game.WorldBaseline);
        world.AdvanceToSecond(1);
        var herd=Source(world,Herd);
        Check(herd.N("elapsed")==1 && herd.N("feed_used")==herd.N("standing/livestock") &&
            herd.N("feed_remaining")+herd.N("feed_used")==herd.N("feed_opening"),
            "Pasture or livestock advanced without an elapsed second");
        Console.WriteLine("PASS ordinary opening and one second of winter fodder");
    }

    static readonly Dictionary<string,string> Sites=new(){
        [River]="fish",[Mine]="ore",[Wood]="timber",[Herd]="livestock",[Herbs]="medicine",[Works]="salt"};

    // Each site has one raw trade. Keep opening grain ample so that work
    // responds to the production inputs and the same monthly labour market.
    static World Fixture(bool adverse=false,string save=null)
    {
        var options=Game.PrepareNewOptions(new WorldOptions{HistoryEnabled=false},Game.WorldBaseline);
        if(adverse)options.Parameters["v5/weather/wet"]=new Record {
            Text={["region"]=Works,["kind"]="rain"},
            Numbers={["from"]=30L*Day+6*3600,["until"]=60L*Day,["rain_per_hour"]=1}};
        var opening=Geography.Create(options);
        foreach(var p in Sites)
        {
            var site=opening.Regions[p.Key];
            foreach(var k in Sites.Values)
            {
                site.Numbers["ecology/"+k]=0;
                site.SectorStock[k]=0;
            }
            site.SectorStock["iron_tools"]=0;
            site.Numbers["ecology/"+p.Value]=p.Key==Mine ? 10 : 3;
            site.Numbers["local_iron_skill"]=p.Key==Mine ? 1 : 0;
            site.Grain=50000;
            site.OpeningSoilWater=site.SoilCapacity;
            site.SoilEvaporationBp=0;
            var basin=opening.Basins[site.Basin];
            basin.OpeningWater=basin.StorageCapacity;
            if(p.Key==Mine)
            {
                site.SectorStock["timber"]=1;
                if(adverse)site.Numbers["ecology/ore"]=0;
            }
            if(p.Key==Herd || p.Key==Wood || p.Key==Herbs)
            {
                site.Numbers["resource_open/"+p.Value]=1;
                long age=p.Key==Wood ? 720L : p.Key==Herbs ? 90L : 120L;
                site.Numbers["resource_age/"+p.Value]=age*Day-1;
                if(adverse && p.Key==Herd)site.Numbers["resource_feed_days"]=0;
                if(adverse && p.Key!=Herd)site.Numbers["resource_age/"+p.Value]=0;
            }
            if(adverse && p.Key==River)
            {
                basin.OpeningWater=0;
                for(int i=0;i<12;i++)basin.RechargeByMonth[i]=0;
            }
        }
        // This herd runs out of feed exactly when the first labour
        // request takes effect. Its surviving breeder cannot be harvested.
        var winter=opening.Regions["xian"];
        winter.Grain=50000;
        foreach(var k in Sites.Values)
        {
            winter.Numbers["ecology/"+k]=k=="livestock" ? 2 : 0;
            winter.SectorStock[k]=0;
        }
        winter.Numbers["resource_feed_days"]=30;
        var ration=opening.Regions["steppe"];
        ration.Numbers["ecology/livestock"]=3;
        ration.Numbers["resource_open/livestock"]=1;
        ration.Numbers["resource_feed_days"]=1;
        // A second mine began with a single remaining accessible lot in
        // the old nonfarm register. Processing it cannot reopen the deposit.
        var remnant=opening.Regions["north_china"];
        remnant.Grain=50000;
        foreach(var k in Sites.Values)
        {
            remnant.Numbers["ecology/"+k]=k=="ore" ? 10 : 0;
            remnant.SectorStock[k]=0;
        }
        remnant.SectorStock["iron_tools"]=0;
        DomainState Initial(Opening o)
        {
            var nonfarm=Nonfarm.Initial(o);
            nonfarm.Rows[remnant.Id].Numbers["standing/ore"]=1;
            return nonfarm;
        }
        OpeningEvidence.Apply(opening);
        var rules=new[]{
            new DomainRule("land","tenure/1",LandTenure.Initial,LandTenure.Plan),
            new DomainRule("nonfarm","textiles/2",Initial,Nonfarm.Plan),
            new DomainRule("environment","environment/1",EnvironmentRules.Initial,EnvironmentRules.Plan),
            new DomainRule("history","history/1",History.Initial,History.Plan),
            new DomainRule("polities","polities/2",Polities.Initial,Polities.Plan),
            new DomainRule("economy","economy/1",Economy.Initial,Economy.Plan),
            new DomainRule("public","public/1",PublicWorks.Initial,PublicWorks.Plan)};
        foreach(var rule in rules)rule.ImplementationId=SourceIdentity.Sha256+"/qa-resource/1";
        return save==null?new World(opening,options,rules):World.Load(save,opening,options,rules);
    }

    static void RealSites()
    {
        var w=Fixture();
        var limited=Fixture(true);
        w.AdvanceToSecond(Day+Day/2);
        var noon=Source(w,"steppe");
        w.AdvanceTo(2);
        var empty=Source(w,"steppe");
        Check(noon.N("feed_remaining")==0 && noon.N("age/livestock")==Day+Day/2 &&
            empty.N("feed_gap")==Day && empty.N("age/livestock")==noon.N("age/livestock"),
            "Running out of forage erased prior growth or credited unfed time");
        w.AdvanceTo(38);
        Check(Source(w,"xian").N("livestock_lost")==1 &&
            w.ReadWorldDay().Rows["local/xian"].N("prod_wip/08/livestock")==1,
            "The winter herd did not lose a lot after eight shifts");
        w.AdvanceTo(39);
        Check(w.ReadWorldDay().Rows["local/xian"].N("prod_input_lost_days")==8,
            "A lost animal left reusable work on the breeding reserve");
        Console.WriteLine("PASS mid-day forage exhaustion and eight shifts retired with the lost animal");
        long drying=44L*Day+18*3600;
        w.AdvanceToSecond(drying-1);
        limited.AdvanceToSecond(drying-1);
        Check(Source(w,Works).N("standing/salt")==0 && Source(w,Works).N("age/salt")==15*12*3600-1 &&
            Source(limited,Works).N("age/salt")==0,"Rain, night or a future second advanced the salt works");
        w.AdvanceToSecond(drying);
        Check(Source(w,Works).N("standing/salt")==1 && Source(w,Works).N("offer/salt")==0 &&
            w.State.Accounts[Works].SectorStock["salt"]==0,"Prepared brine entered inventory early");
        w.AdvanceToSecond(60L*Day-1);
        Check(Source(w,Mine).N("standing/ore")==10 && w.State.Accounts[Mine].SectorStock["ore"]==0 &&
            Source(w,River).N("taken/fish")==0,"An extraction preview debited stocks");
        var copy=Fixture(save:w.Save());
        string token=w.DayPhaseToken();
        copy.CommitDayPhase(60,"P2",token);
        copy.CommitDayPhase(60,"P2",token);
        w.AdvanceTo(60);
        limited.AdvanceTo(60);
        Check(copy.StateHash()==w.StateHash(),"Interrupted or repeated posting duplicated raw goods");
        var second=w.State;
        Check(Made(w,2,Mine,"ore")==2 && Source(w,Mine).N("standing/ore")==8 &&
            second.Accounts[Mine].SectorStock["ore"]==2 && Made(limited,2,Mine,"ore")==0,
            "The ore worker issued more than the actual deposit");
        Check(Made(w,2,"north_china","ore")==1 && Source(w,"north_china").N("standing/ore")==0,
            "A carried deposit was added to the opening capacity");
        Check(Made(w,2,River,"fish")==1 && Made(limited,2,River,"fish")==0 &&
            Source(limited,River).N("habitat_water")==0 && Source(w,River).N("standing/fish")==2,
            "Fishing ignored residual water or failed to debit the catch");
        Check(Source(limited,Herd).N("livestock_lost")==1 && Source(limited,Herd).N("standing/livestock")==0 &&
            limited.State.Accounts[Herd].SectorStock["livestock"]==0,"Hunger put a lost animal into storage");
        Check(Source(w,Herd).N("age/livestock")==180L*Day-1 && Source(w,Herd).N("standing/livestock")==1,
            "Young stock matured without the final second of feed");
        Console.WriteLine("PASS finite deposits, one remaining legacy lot, fish habitat, salt timing, hunger and P2 replay");
        w.AdvanceToSecond(60L*Day+1);
        Check(Source(w,Herd).N("standing/livestock")==2 && Source(w,Herd).N("offer/livestock")==0,
            "Maturity rewrote the morning roster");
        w.AdvanceToSecond(60L*Day+2);
        foreach(string id in new[]{Wood,Herbs})
        {
            string kind=Sites[id];
            var site=Source(w,id);
            Check(site.N("standing/"+kind)==2 && site.N("offer/"+kind)==0 &&
                site.N("fertility_bp")<10000,"Missing the last moist growth seconds or disregarding soil");
        }
        w.AdvanceTo(90);
        limited.AdvanceTo(90);
        var third=w.State;
        var factory=third.Batches[3].Industry[Mine];
        Check(factory.SectorProduced.GetValueOrDefault("iron_tools")==1 && factory.SectorUsed["ore"]==1 &&
            third.Accounts[Mine].SectorStock["ore"]==2+Made(w,3,Mine,"ore")-1 &&
            Source(w,Mine).N("standing/ore")==8-Made(w,3,Mine,"ore") &&
            Source(w,"north_china").N("standing/ore")==0,"Smelting debited geology or a quarterly update refilled it");
        Check(Made(w,3,Works,"salt")>0 && Made(limited,3,Works,"salt")==0 &&
            Made(w,2,Works,"salt")==0,"Late or rain-soaked brine received a full period of work");
        var fishMeals=w.ReadWorldDay().Rows["diet/"+River];
        Check(fishMeals.N("month_fish_eaten")==1 && fishMeals.N("month_fish_lost")==0 &&
            fishMeals.N("closing_fish")==0 && Made(w,3,River,"fish")==0,
            "The landed catch did not pass through one meal before the next catch");
        Check(Source(w,River).N("age/fish")==30L*Day && Source(w,River).N("renewed/fish")==0,
            "A new quarter matured a fish cohort too early");
        foreach(string id in new[]{Wood,Herbs,Herd})
            Check(Made(w,3,id,Sites[id])==0,"A late start supplied thirty shifts");
        w.AdvanceTo(120);
        limited.AdvanceTo(120);
        foreach(string id in new[]{Wood,Herbs,Herd})
        {
            string k=Sites[id];
            var site=Source(w,id);
            Check(Made(w,4,id,k)==1 && Made(limited,4,id,k)==0 && site.N("standing/"+k)==1 &&
                site.N("taken/"+k)==1 && site.N("renewed/"+k)==1 && w.State.Accounts[id].SectorStock[k]==1,
                "A young cohort was harvested, a mature lot vanished or breeding stock was exhausted at "+id);
        }
        var catchment=Source(w,River);
        Check(catchment.N("renewed/fish")==1 && catchment.N("taken/fish")==2 &&
            Made(w,4,River,"fish")==1 && catchment.N("standing/fish")==2 &&
            w.State.Accounts[River].SectorStock["fish"]==1,
            "The new cohort or the second landed catch was counted twice");
        Check(Source(w,Herd).N("feed_grown")>0 && Made(limited,4,Works,"salt")>0,
            "Pasture or salt works did not recover");
        w.AdvanceToSecond(120L*Day+1);
        Check(Source(w,River).N("season")==5 && Source(w,River).N("offer/fish")==0 &&
            Source(w,River).N("standing/fish")==catchment.N("standing/fish"),"The spawning refuge was fished or erased");
        Console.WriteLine("PASS ore into tools, delayed salt, fed calf, timber and herbs into inventory, fish renewal and seasonal rest");
    }

    static void Main()
    {
        Ordinary();
        RealSites();
    }
}
