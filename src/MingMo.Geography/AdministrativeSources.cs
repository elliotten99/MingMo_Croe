using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace MingMo.Core.Spatial
{
    // Embedded once, with no dependency on the checkout or the working directory.
    // Only fresh Record objects are ever returned to observers.
    internal sealed class AdministrativeSources
    {
        internal static readonly AdministrativeSources Instance = new AdministrativeSources();
        internal readonly SortedDictionary<string, Unit> Units = new SortedDictionary<string, Unit>(StringComparer.Ordinal);
        internal readonly string UnitsHash, PointsHash, PeriodsHash;

        internal sealed class Unit
        {
            internal readonly string Id, Parent, Path, Name, Kind, Class, Volume, Url, Type, CoordinateStatus;
            internal readonly int Level, Priority;
            internal readonly List<Period> Periods = new List<Period>();
            internal string[] Point;

            internal Unit(string[] row)
            {
                Id = row[0];
                Parent = row[1];
                Path = row[2];
                Name = row[3];
                Kind = row[4];
                Class = row[5];
                Level = Parse(row[6]);
                Volume = row[7];
                Url = row[8];
                Type = row[9];
                CoordinateStatus = row[10];
                Priority = Parse(row[11]);
            }
        }

        internal sealed class Period
        {
            internal readonly string Parent, Status, Url, Locator, Basis;
            internal readonly int? First, Last;

            internal Period(string[] row)
            {
                Parent = row[1];
                Status = row[2];
                Url = row[5];
                Locator = row[6];
                Basis = row[7];
                if (Status == "inferred")
                {
                    First = Parse(row[3]);
                    Last = Parse(row[4]);
                    if (First < 1627 || Last > 1644 || First > Last || Parent == "")
                        throw new InvalidDataException("Invalid administrative period: " + row[0]);
                }
                else if ((Status != "historical_only" && Status != "pending") || Parent != "" || row[3] != "" || row[4] != "")
                    throw new InvalidDataException("Unknown administrative evidence: " + row[0]);
            }

            internal bool Covers(int year) => First <= year && year <= Last;
        }

        private static int Parse(string text) => int.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);

        // Fixed flat CSV dialect checked by tools/ming_admin/check.py. Fail on
        // new dialects instead of silently misreading a quoted field.
        private static string Load(string name, string header, Action<string[]> consume, string expected = null)
        {
            using var stream = typeof(AdministrativeSources).Assembly.GetManifestResourceStream(name)
                ?? throw new InvalidDataException("Missing " + name);
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true), false);
            var text = reader.ReadToEnd().Replace("\r\n", "\n");
            using var hash = SHA256.Create();
            var digest = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(text)))
                .Replace("-", "").ToLowerInvariant();
            if (expected != null && digest != expected)
                throw new InvalidDataException("MingAdmin snapshot differs: " + name);
            using var lines = new StringReader(text);
            if (lines.ReadLine() != header || text.IndexOf('"') >= 0 || text.IndexOf('\r') >= 0)
                throw new InvalidDataException("Unsupported " + name + " table");
            int width = header.Split(',').Length;
            string line;
            while ((line = lines.ReadLine()) != null)
            {
                var fields = line.Split(',');
                if (fields.Length != width) throw new InvalidDataException("Wrong column count in " + name);
                consume(fields);
            }
            return digest;
        }

        private AdministrativeSources()
        {
            UnitsHash = Load("units",
                "unit_id,parent_unit_id,path,name,kind,admin_level,level,source_volume,source_url,record_type,coordinate_status,priority_review",
                row => Units.Add(row[0], new Unit(row)),
                "4ce4ace3d46477a21a0096b3ec93aa5f4562f22598a7f9f50af40006e920ef6b");
            PointsHash = Load("points",
                "unit_id,latitude,longitude,coordinate_source,source_record_id,license,license_url,source_url,match_confidence,historical_seat_review,priority_review",
                row => Units[row[0]].Point = row,
                "c4605c971a56806a834bae7f1197ab601c78a6af00883152309b16cc1847cfe5");
            PeriodsHash = Load("periods",
                "unit_id,parent_unit_id,status,first_year,last_year,source_url,locator,basis",
                row => Units[row[0]].Periods.Add(new Period(row)));

            foreach (var u in Units.Values)
            {
                foreach (var period in u.Periods)
                {
                    if (u.Level == 1 || period.Url == "" || period.Basis == "" ||
                        period.Locator != "卷" + u.Volume + "·" + u.Path)
                        throw new InvalidDataException("Missing administrative evidence: " + u.Id);
                    if (period.Status != "inferred")
                    {
                        if (u.Periods.Count != 1) throw new InvalidDataException("Conflicting review: " + u.Id);
                        continue;
                    }
                    var parent = Units[period.Parent];
                    for (int year = period.First.Value; year <= period.Last.Value; year++)
                        if (parent.Level >= u.Level || u.Periods.Count(p => p.Covers(year)) != 1 ||
                            (parent.Level != 1 && !parent.Periods.Any(p => p.Covers(year))))
                            throw new InvalidDataException("Ambiguous or incomplete ancestry: " + u.Id);
                }
            }

            if (AdministrativeIndex.Count != Units.Count) throw new InvalidDataException("Core geography size mismatch");
            foreach (var unit in Units.Values)
            {
                var place = AdministrativeIndex.Find(unit.Id);
                if (place == null || place.SourceParent != unit.Parent || place.Name != unit.Name || place.Level != unit.Class)
                    throw new InvalidDataException("Core geography identity mismatch: " + unit.Id);
                for (int year = 1627; year <= 1644; year++)
                    if (place.ParentIn(year) != (unit.Periods.SingleOrDefault(p => p.Covers(year))?.Parent ?? ""))
                        throw new InvalidDataException("Core geography period mismatch: " + unit.Id);
            }
        }
    }
}
