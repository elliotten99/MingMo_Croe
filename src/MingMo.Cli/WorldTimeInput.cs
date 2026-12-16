using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using MingMo.Core;

namespace MingMo.Cli
{
    internal static class WorldTimeInput
    {
        public static long Parse(string day,string time)
        {
            if(!int.TryParse(day,NumberStyles.None,CultureInfo.InvariantCulture,out int n) || n<1 ||
               !TimeOnly.TryParseExact(time,"HH:mm:ss",CultureInfo.InvariantCulture,DateTimeStyles.None,out var t))
                throw new ArgumentException("Use a one-based world day and HH:MM:SS.");
            return (n-1L)*World.SecondsPerDay+t.Hour*3600+t.Minute*60+t.Second;
        }

        public static void Load(string path,WorldOptions options)
        {
            if(new FileInfo(path).Length>1024*1024)throw new ArgumentException("Scenario too large.");
            using var doc=JsonDocument.Parse(File.ReadAllBytes(path),new JsonDocumentOptions{MaxDepth=4});
            var root=doc.RootElement;
            if(root.ValueKind!=JsonValueKind.Object)throw new ArgumentException("Expected indexed world inputs.");
            foreach(var entry in root.EnumerateObject())
            {
                if(entry.Name!="v5/atlas" && entry.Name!="v5/working_credit_hold" && entry.Name!="v5/foreign" &&
                    entry.Name!="panel/huai_v1" && entry.Name!="v5/opening/carry" && entry.Name!="v5/soil" && entry.Name!="v5/grain/horizon" &&
                    entry.Name!="v5/warning" && entry.Name!="v5/faculty" && entry.Name!="v5/wear" && entry.Name!="v5/sowing" &&
                    entry.Name!=World.RationPacing && entry.Name!=World.MarketIntroductions && entry.Name!="v5/mutual" && entry.Name!="v5/settlements" && entry.Name!="v5/garden" &&
                    !entry.Name.StartsWith("v5/tender/lot/",StringComparison.Ordinal) &&
                    !entry.Name.StartsWith("v5/tender/counter/",StringComparison.Ordinal) &&
                    entry.Name!=World.SevereRationExposureOption &&
                    !new[]{"v5/garden/","v5/textile/","v5/debt/","v5/linkstop/","v5/foreign/","v5/reach/","v5/canal/","v5/trade/","v5/closure/","v5/weather/","v5/duty_stop/","v5/revoke_appointment/"}
                    .Any(p=>entry.Name.StartsWith(p,StringComparison.Ordinal) && entry.Name.Length>p.Length))
                    throw new ArgumentException("Unknown world input "+entry.Name);
                var row=new Record();
                foreach(var field in entry.Value.EnumerateObject())
                {
                    if(row.Text.ContainsKey(field.Name)||row.Numbers.ContainsKey(field.Name))
                        throw new ArgumentException("Duplicate field "+field.Name);
                    if(field.Value.ValueKind==JsonValueKind.String)row.Text.Add(field.Name,field.Value.GetString());
                    else if(field.Value.ValueKind==JsonValueKind.Number && field.Value.TryGetInt64(out var n))
                        row.Numbers.Add(field.Name,n);
                    else throw new ArgumentException("Use integer or string values in world inputs.");
                }
                options.Parameters.Add(entry.Name,row);
            }
        }
    }
}
