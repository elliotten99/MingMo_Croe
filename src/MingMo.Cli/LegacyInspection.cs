using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace MingMo.Cli
{
    // Diagnostic projection of the released seven-region checkpoint. Its pending
    // events, private knowledge and ownership are not transferable by renaming regions.
    internal static class LegacyInspection
    {
        internal static object Read(string path)
        {
            byte[] raw=File.ReadAllBytes(path);
            using var doc=JsonDocument.Parse(raw);
            var root=doc.RootElement;
            int schema=root.GetProperty("schema").GetInt32();
            if(schema!=4 && schema!=5) throw new InvalidDataException("Expected Python save schema 4 or 5.");
            var region=root.GetProperty("regional_state");
            var accounts=region.GetProperty("accounts").EnumerateObject().ToDictionary(x=>x.Name,x=>Balance(x.Value));
            var transfers=region.GetProperty("transfers").EnumerateObject()
                .Where(p=>p.Value.GetProperty("arrived").ValueKind==JsonValueKind.Null).ToArray();
            var transit=transfers.Select(p=>Balance(p.Value)).ToArray();
            long treasury=region.GetProperty("treasury").GetProperty("silver").GetInt64();
            return new { schema,day=root.GetProperty("day").GetInt32(),source_sha256=Convert.ToHexString(SHA256.HashData(raw)).ToLowerInvariant(),
                content_sha256=root.GetProperty("content_pack").GetProperty("sha256").GetString(),regions=accounts,
                treasury_silver=treasury,transit=transfers.Length,
                in_transit=totals(transit),regional_and_in_transit_plus_named_treasury=totals(accounts.Values.Concat(transit),treasury),
                transfer_to_csharp="inspection_only",pending_ids=transfers.Select(t=>t.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray(),
                note="Released legacy regions, pending events and knowledge are retained in the original file. New cash accounts or entitlements are not inferred."};
        }
        internal sealed class Assets { public long people,grain,silver; }
        static Assets Balance(JsonElement row) =>new Assets { people=row.GetProperty("people").GetInt64(),grain=row.GetProperty("grain").GetInt64(),silver=row.GetProperty("silver").GetInt64() };
        static Assets totals(IEnumerable<Assets> rows,long treasury=0) =>new Assets {people=rows.Sum(x=>x.people),grain=rows.Sum(x=>x.grain),silver=treasury+rows.Sum(x=>x.silver)};
    }
}
