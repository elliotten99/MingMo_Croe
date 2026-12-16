"""Regenerate the day-level calendar from a pinned local 6tail zip. See docs/V5Calendar.md."""
import argparse
import hashlib
import subprocess
import tempfile
import zipfile
from datetime import date
from pathlib import Path

TABLE = Path(__file__).resolve().parents[1] / "src/MingMo.Core/Continuity/Calendar/CalendarTable.g.cs"
LUNAR = "lunar-csharp-6408ebd4a4de7c70b45ab68ef4e2eaa1f33f8eb0/"
CHECK = "ChineseCalendar-2900a9782910b15532440c293e748c7ba10e21cb/"
PINS = {
    LUNAR: "2b710f2983dca68e2912adab3fdf12dbb378a8df0ccefd030365d66d22ceb15b",
    CHECK: "df94956c4481ac91acbd525203abd33eb7c22c3314753df52bf10db5b7dc2b9b",
}
NAMES = "小寒 大寒 立春 雨水 惊蛰 春分 清明 谷雨 立夏 小满 芒种 夏至 小暑 大暑 立秋 处暑 白露 秋分 寒露 霜降 立冬 小雪 大雪 冬至".split()

PROBE = """
using System;
using System.Globalization;
using Lunar;
using Lunar.Util;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
for (var d=new DateTime(1626,12,1); d<new DateTime(1645,2,1); d=d.AddDays(1)) {
    var lunar = new Lunar.Lunar(d);
    if (lunar.Day==1)
        Console.WriteLine($"M {d:yyyyMMdd} {lunar.Year} {lunar.Month}");
    // JieQi supplies a nearby date and the name. Use calendrical CalcQi for the day.
    if (lunar.JieQi.Length>0) {
        var jd = ShouXingUtil.CalcQi(lunar.Solar.JulianDay - Solar.J2000) + Solar.J2000;
        var s = Solar.FromJulianDay(jd);
        Console.WriteLine($"Q {s.Year}{s.Month:00}{s.Day:00} {lunar.JieQi}");
    }
}
"""

# Only invoke the external comparator. Its output never feeds the table generator.
COMPARATOR = r"""
const fs = require('fs'), vm = require('vm');
for (const name of ['calendarData','calendar'])
    vm.runInThisContext(fs.readFileSync(name+'.js','utf8'));
const encodeCivil = (year,n) => new Date(Date.UTC(year,0,n)).toISOString().slice(0,10).replaceAll('-','');
const months = ChineseToGregorian();
const soltermNames = Array.from({length:24},(_,i)=>i);
for (let year=1626; year<=1645; year++) {
    const m=sortMonths(months.find(x=>x[0]===year));
    m.cmonthDate.forEach((d,i)=>console.log('M',encodeCivil(year,d),year,m.cmonthNum[i]));
    const s=addCalSolterms(0,2,{soltermNames},{year,mday:[0,366],region:'default'},0);
    for(const [,i,d] of s.matchAll(/\[(\d+)\] (\d+)</g)) console.log('Q',encodeCivil(year,+d),i);
}
"""


def stage(archive, root, directory):
    digest = hashlib.sha256()
    files = {}
    with zipfile.ZipFile(archive) as z:
        for key in sorted(z.namelist()):
            if not key.startswith(root):
                continue
            path = key[len(root):]
            selected = (path.startswith("lunar/") and path.endswith(".cs") if root == LUNAR
                        else path in ("src/calendar.js", "src/calendarData.js"))
            if selected or path == "LICENSE":
                files[path] = z.read(key)
                digest.update(path.encode() + b"\0" + hashlib.sha256(files[path]).digest())
    if digest.hexdigest() != PINS[root]:
        raise SystemExit("Unexpected source or license for " + root)
    for path, content in files.items():
        (directory / Path(path).name).write_bytes(content)


def boundaries(output, reference=False):
    months, terms = [], []
    for line in output.splitlines():
        fields = line.split()
        if not fields or fields[0] not in ("M", "Q"):
            continue
        day = int(fields[1])
        if fields[0] == "M" and 16261201 <= day < 16450201:
            months.append((day, int(fields[2]), int(fields[3])))
        elif fields[0] == "Q" and 16261215 <= day < 16450112:
            terms.append((day, int(fields[2]) if reference else NAMES.index(fields[2])))
    if len(months) != 225 or len(terms) != 434:
        raise SystemExit("Incomplete boundaries")
    for values, allowed in ((months, (29, 30)), (terms, (15, 16))):
        dates = [date.fromisoformat(str(x[0])) for x in values]
        if any((b - a).days not in allowed for a, b in zip(dates, dates[1:])):
            raise SystemExit("Unexpected gap")
    if any(n != (i - 1) % 24 for i, (_, n) in enumerate(terms)):
        raise SystemExit("Unexpected term order")
    return months, terms


def generate(archive):
    with tempfile.TemporaryDirectory() as tmp:
        path = Path(tmp)
        stage(archive, LUNAR, path)
        (path / "NuGet.Config").write_text("<configuration><packageSources><clear/></packageSources></configuration>")
        (path / "Probe.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>net8.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup>
</Project>""")
        (path / "Program.cs").write_text(PROBE, encoding="utf8")
        return boundaries(subprocess.check_output(["dotnet", "run", "-c", "Release"], cwd=tmp, encoding="utf8"))


def compare(archive, calculated):
    with tempfile.TemporaryDirectory() as tmp:
        stage(archive, CHECK, Path(tmp))
        expected = boundaries(subprocess.check_output(
            ["node", "-"], input=COMPARATOR, cwd=tmp, encoding="utf8"), reference=True)
    for label, left, right in zip(("month", "term"), calculated, expected):
        diffs = [(a, b) for a, b in zip(left, right) if a != b]
        if diffs:
            raise SystemExit(f"{label} conflicts: {diffs}")
        print(f"{len(left)} {label} boundaries agree (including guards)")


def render(months, terms):
    def array(name, data):
        lines = [f"        private static readonly int[] {name} =", "        {"]
        for i in range(0, len(data), 8):
            lines.append("            " + ", ".join(map(str, data[i:i+8])) + ",")
        return "\n".join(lines + ["        };", ""])
    return ("// Generated by tools/v5_calendar.py from 6tail lunar-csharp (MIT). See docs/V5Calendar.md.\n"
            "namespace MingMo.Core.Continuity\n{\n    public static partial class HistoricalCalendar\n    {\n"
            + array("MonthStarts", [d for d, _, _ in months])
            + array("MonthLabels", [y*100+m if m>0 else -y*100+m for _, y, m in months])
            + array("TermStarts", [d for d, _ in terms]) + "    }\n}\n").encode()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("lunar_zip", type=Path)
    parser.add_argument("--compare", type=Path, metavar="CHINESE_CALENDAR_ZIP")
    parser.add_argument("--write", action="store_true", help="replace the generated table")
    args = parser.parse_args()
    calculated = generate(args.lunar_zip)
    result = render(*calculated)
    if args.compare:
        compare(args.compare, calculated)
    if args.write:
        TABLE.write_bytes(result)
    elif TABLE.read_bytes() != result:
        raise SystemExit("Generated table differs")
    print("calendar table sha256", hashlib.sha256(result).hexdigest())


if __name__ == "__main__":
    main()
