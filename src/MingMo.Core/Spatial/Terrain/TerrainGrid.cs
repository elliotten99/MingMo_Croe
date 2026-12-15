using System;
using System.Collections.Generic;
using System.Globalization;

namespace MingMo.Core.Spatial
{
    /// <summary>
    /// Modern GLOBE quarter-degree samples. Coordinates are degrees times 100000.
    /// Cells include their west and south edges. IDs count east then north from
    /// (95E,15N). The non-ocean sample share includes lakes and is not area-weighted.
    /// </summary>
    public static class TerrainGrid
    {
        public const int Width = 160, Height = 140, StepE5 = 25000;
        private const int West = 9500000, South = 1500000;

        private static int Index(int lonE5, int latE5)
        {
            if (lonE5 < West || lonE5 >= West + Width * StepE5)
                throw new ArgumentOutOfRangeException(nameof(lonE5));
            if (latE5 < South || latE5 >= South + Height * StepE5)
                throw new ArgumentOutOfRangeException(nameof(latE5));
            return (latE5 - South) / StepE5 * Width + (lonE5 - West) / StepE5;
        }

        private static string Id(int index) => "q" + index.ToString("D5", CultureInfo.InvariantCulture);

        /// <summary>Adjacent cell IDs in east, north, west, south order, skipping the exterior.</summary>
        public static IReadOnlyList<string> Neighbors(int lonE5, int latE5)
        {
            int i = Index(lonE5, latE5);
            var ids = new List<string>(4);
            if (i % Width < Width - 1) ids.Add(Id(i + 1));
            if (i < Width * (Height - 1)) ids.Add(Id(i + Width));
            if (i % Width > 0) ids.Add(Id(i - 1));
            if (i >= Width) ids.Add(Id(i - Width));
            return ids;
        }

        /// <summary>Round shares and means to nearest integer, ties away from zero.</summary>
        public static Record Read(int lonE5, int latE5)
        {
            int i = Index(lonE5, latE5);
            Span<byte> bytes = stackalloc byte[9];
            if (!Convert.TryFromBase64Chars(TerrainData.Cells.AsSpan(i * 12, 12), bytes, out int size)
                || size != bytes.Length)
                throw new FormatException("Invalid terrain cell");

            int count = bytes[0] | bytes[1] << 8;
            var row = new Record();
            row.Text["cell"] = Id(i);
            row.Numbers["land_bp"] = (count * 10000 + 450) / 900;
            if (count == 0) return row;
            int min = unchecked((short)(bytes[2] | bytes[3] << 8));
            int max = unchecked((short)(bytes[4] | bytes[5] << 8));
            // Sign-extend the most significant byte of the little-endian 24-bit sum.
            int sum = bytes[6] | bytes[7] << 8 | unchecked((sbyte)bytes[8]) << 16;
            row.Numbers["mean_m"] = (sum + Math.Sign(sum) * (count / 2)) / count;
            row.Numbers["min_m"] = min;
            row.Numbers["max_m"] = max;
            row.Numbers["relief_m"] = max - min;
            return row;
        }
    }
}
