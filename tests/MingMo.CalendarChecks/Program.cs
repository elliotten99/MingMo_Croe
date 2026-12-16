using System;
using System.Globalization;
using MingMo.Core;
using MingMo.Core.Continuity;
using static MingMo.Core.Continuity.HistoricalCalendar;

CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("th-TH");
var start = new Opening { StartYear=1627, StartMonth=1 };
var last = new Opening { StartYear=1644, StartMonth=12 };
const int day = 86400;
var epoch = new DateTime(1627,1,1);

void Check(bool value, string what)
{
    if (!value) throw new Exception(what);
}

void Reject(Action read)
{
    try { read(); }
    catch (ArgumentException) { return; }
    throw new Exception("Expected invalid date or elapsed time to be rejected");
}

// Literal anchors checked separately against both pinned calendars.
var first = ReadRecord(start,0);
Check(first.S("gregorian_date")=="1627-01-01" && first.N("continuous_day")==1 &&
    first.N("lunar_year")==1626 && first.N("lunar_month")==11 && first.N("lunar_day")==14 &&
    first.N("xun")==2 && first.N("xun_end_seconds")==7*day && first.N("lunar_month_end_seconds")==16*day &&
    first.S("solar_term")=="冬至" && first.S("solar_term_start")=="1626-12-21" &&
    first.S("solar_term_end_exclusive")=="1627-01-06","opening and previous winter solstice");
Check(first.S("regional_basis")=="unverified" && first.S("agriculture_window")=="candidate_only" &&
    first.S("calendar_version").Length>0,"evidence limits");
first.Numbers["lunar_day"]=99;
Check(ReadRecord(start,0).N("lunar_day")==14,"independent snapshots");
Check(Read(start,5*day-1).SolarTerm.Name=="冬至" && Read(start,5*day).SolarTerm.Name=="小寒",
    "calendrical pingqi, not astronomical longitude");
Check(Read(start,46*day).Lunar.Day==1 && Read(start,46*day).Lunar.MonthLength==29 &&
    Read(start,46*day).Lunar.Month==1,"1627 new year");
Check(Read(start,59*day).Gregorian==new DateTime(1627,3,1),"operational month drift");
Check(Read(start,424*day).Gregorian==new DateTime(1628,2,29),"Gregorian leap day");
Check(Read(last,0).Gregorian==new DateTime(1644,12,1) && Read(last,0).Lunar.Day==3,
    "1644 opens in December");
Check(Read(last,31*day-1).Lunar.Day==3 && Read(last,31*day-1).SolarTerm.Name=="冬至","last second");
var after = ReadRecord(last,31*day);
Check(after.S("gregorian_date")=="1645-01-01" && !after.Numbers.ContainsKey("lunar_year") &&
    !after.Text.ContainsKey("solar_term"),"no reconstructed data outside range");
Check(Read(start,long.MaxValue).Gregorian==null && Read(start,long.MaxValue).SecondOfDay==55807,
    "overflow keeps elapsed day and clock");
foreach (var (second, name) in new[]{(0,"子"),(3599,"子"),(3600,"丑"),(82799,"亥"),(82800,"子"),(86399,"子")})
    Check(Read(start,second).DoubleHour==name,"double hour boundary");

foreach (var (date,year,month) in new[]{
    (new DateTime(1629,5,23),1629,4), (new DateTime(1631,12,23),1631,11),
    (new DateTime(1634,9,22),1634,8), (new DateTime(1637,5,24),1637,4),
    (new DateTime(1640,2,22),1640,1), (new DateTime(1642,12,22),1642,11)})
    Check(FromLunar(start,year,month,true,1)==(date-epoch).Days*day,"intercalary month "+year);
Check(FromLunar(start,1639,5,false,1)==(new DateTime(1639,6,1)-epoch).Days*day,"1639 disputed moon");
Check(FromLunar(start,1644,3,false,19)==(new DateTime(1644,4,25)-epoch).Days*day,"1644 third month");

for (int year=1627; year<=1644; ++year)
{
    var opening=new Opening { StartYear=year, StartMonth=year==1644 ? 12 : 1 };
    var expected=new DateTime(year,year==1644 ? 12 : 1,1);
    var observed=Read(opening,0);
    var lunar=observed.Lunar;
    Check(observed.Gregorian==expected && observed.ContinuousDay==1 &&
        FromLunar(opening,lunar.Year,lunar.Month,lunar.IsLeapMonth,lunar.Day)==0,"opening "+year);
}

var names="小寒 大寒 立春 雨水 惊蛰 春分 清明 谷雨 立夏 小满 芒种 夏至 小暑 大暑 立秋 处暑 白露 秋分 寒露 霜降 立冬 小雪 大雪 冬至".Split(' ');
int moons=0, leap=0, terms=0;
for (int i=0; i<6575; ++i)
{
    var date=epoch.AddDays(i);
    var end=Read(start,(i+1)*day-1);
    var moon=end.Lunar;
    if (moon.Day==1) { ++moons; if (moon.IsLeapMonth) ++leap; }
    if (end.SolarTerm.Start==date)
    {
        Check(end.SolarTerm.Name==names[terms%24],"term sequence");
        ++terms;
    }
    Check(moon.MonthLength is 29 or 30 && moon.Day>=1 && moon.Day<=moon.MonthLength,"month length");
    Check(end.SolarTerm.Start<=date && date<end.SolarTerm.EndExclusive,"term bounds");
    Check(end.Gregorian==date.AddSeconds(86399) && end.ContinuousDay==i+1 && end.SecondOfDay==86399 &&
        ToElapsedSeconds(start,end.Gregorian.Value)==end.ElapsedSeconds &&
        FromLunar(start,moon.Year,moon.Month,moon.IsLeapMonth,moon.Day,86399)==end.ElapsedSeconds,
        "round trip "+i);
    var next=Read(start,(i+1)*day).Lunar;
    if (next==null) { Check(i==6574,"truncated range"); continue; }
    Check(moon.XunDays is 9 or 10 && (moon.XunDays==9)==(moon.Xun==3 && moon.MonthLength==29),
        "small month has a nine-day last xun");
    bool change=moon.Day==moon.MonthLength;
    Check(next.Day==(change ? 1 : moon.Day+1) &&
        next.Xun==(change ? 1 : moon.Day is 10 or 20 ? moon.Xun+1 : moon.Xun),"month or xun rollover");
    Check((moon.XunEndSeconds==end.ElapsedSeconds+1)==(change || moon.Day is 10 or 20) &&
        (moon.MonthEndSeconds==end.ElapsedSeconds+1)==change,"exclusive endpoints");
}
Check(moons==223 && leap==6 && terms==432,"complete boundary counts");
Reject(()=>Read(start,-1));
Reject(()=>Read(new Opening {StartMonth=13},0));
Reject(()=>ToElapsedSeconds(start,epoch.AddSeconds(-1)));
Reject(()=>ToElapsedSeconds(start,epoch.AddTicks(1)));
Reject(()=>ToElapsedSeconds(start,DateTime.SpecifyKind(epoch,DateTimeKind.Utc)));
Reject(()=>FromLunar(start,1627,1,false,30));
Reject(()=>FromLunar(start,1627,1,true,1));
Reject(()=>FromLunar(start,1627,1,false,1,day));
Reject(()=>FromLunar(last,1644,12,false,4));
Reject(()=>FromLunar(last,1644,11,false,2));
Console.WriteLine($"PASS calendar: 6575 days, {moons} month starts ({leap} leap), {terms} solar terms");
