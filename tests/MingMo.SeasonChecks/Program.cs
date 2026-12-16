using MingMo.Core;
using MingMo.Core.Continuity;

static void Check(bool ok,string why)
{
    if(!ok)throw new InvalidOperationException(why);
}
int periods=0, harvests=0, adjustments=0, maxError=0;
foreach(var start in Enumerable.Range(1627,18))
{
    var o=Geography.Create(Game.PrepareNewOptions(new WorldOptions{StartYear=start},Game.WorldBaseline));
    var epoch=new DateTime(start,o.StartMonth,1);
    int number=0;
    // Includes long synthetic continuation so leap centuries and a late opening are exercised.
    for(int year=start;year<=start+400;++year)
    {
        long recharge=0;
        int count=0;
        for(int season=year==start ? o.StartMonth : 1;season<=12;season++)
        {
            int first=SeasonalWindow.First(o,year,season),last=SeasonalWindow.Last(o,year,season);
            Check(first==number+1 && (last==first || (last==first+1 && season==12)),"missing or duplicate calendar interval");
            long rain=0;
            for(int b=first;b<=last;b++)
            {
                number=b;periods++;count++;
                var s=SeasonalWindow.At(o,b);
                var center=epoch.AddDays((b-1)*30L+15);
                Check(s.Year==year && s.Season==season && center.Year==year,"wrong year for period midpoint");
                Check(s.Position==b-first && s.Length==last-first+1,"split does not round trip");
                rain+=s.Share(101);
                int diff=Math.Abs((center-new DateTime(year,season,15)).Days);
                Check(diff<=36,"date drifts across years");
                if(s.Length==2)
                {
                    Check(o.Regions.Values.All(r=>!r.HarvestMonths.Contains(season) && !r.GrowingMonths.Contains(season)),
                        "repeated crop or growing stage");
                    if(s.Position==1)adjustments++;
                }
                if(start==1627 && year<=1644)
                    foreach(var r in o.Regions.Values)
                        if(r.HarvestMonths.Contains(season)){harvests++;maxError=Math.Max(diff,maxError);}
            }
            Check(rain==101,"repeated or lost scheduled recharge");
            recharge+=rain;
        }
        if(year>start)Check((count==12 || count==13) && recharge==1212,"annual envelope");
        if(start==1627 && year==1644)
            Check(harvests==18*o.Regions.Values.Sum(r=>r.HarvestMonths.Count) && maxError<=21,"drifting local crops");
    }
}
Console.WriteLine($"PASS {periods} periods, {adjustments} extensions, {harvests} 1627-1644 crop windows, max midpoint displacement {maxError}d");
if(args.Contains("short"))return;

var options=new WorldOptions{StartYear=1627,Shock=true,HistoryEnabled=true};
var opening=Geography.Create(Game.PrepareNewOptions(options,Game.WorldBaseline));
var w=Game.OpenNew(options,Game.WorldBaseline);
int extra=SeasonalWindow.Last(opening,1629,12);
Check(extra==37,"first correction year");
int stop=(extra-1)*30;
w.AdvanceToSecond((long)stop*World.SecondsPerDay-1);
var save=w.Save();
var copy=Game.Restore(save);
w.AdvanceTo(stop);
var window=w.ReadWorldTime().Rows["season"];
Check(window.N("year")==1629 && window.N("season")==12 && window.N("part")==2 &&
    window.N("close")==extra*30L*World.SecondsPerDay,"wrong open window");
w.AdvanceTo((extra+6)*30);
copy.AdvanceToSecond(w.ElapsedSeconds);
Check(w.StateHash()==copy.StateHash(),"seasonal boundary restore changed time");
var state=w.State;
foreach(var b in state.Batches.Values)
{
    var label=SeasonalWindow.At(opening,b.Month);
    Check(b.Year==label.Year && b.MonthOfYear==label.Season && b.CutoffExclusive==b.Month*30,"shifted accounting close");
    foreach(var r in opening.Regions.Values)
    {
        var f=b.Facts["environment"].Single(t=>t.Subject==r.Id && t.Topic=="region_environment_settled");
        Check(f.N("harvest")== (r.HarvestMonths.Contains(label.Season)?1:0),"extra or skipped regional harvest");
    }
}
Check(state.Batches[extra].Regions.Values.All(a=>a.Produced==0) &&
      state.Batches[extra+1].Year==1630 && state.Batches[extra+1].MonthOfYear==1,"false winter crop");
Console.WriteLine($"PASS D{w.Day} actual history and live water, field work, seasonal cut, interruption and recovery");
