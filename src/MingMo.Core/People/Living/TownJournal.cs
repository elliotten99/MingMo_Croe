using System;
using System.IO;

namespace MingMo.Core
{
    public static partial class WorldSave
    {
        // An ASCII envelope over one ordinary segmented checkpoint. The
        // checksum binds both parts; it does not authenticate the author.
        const string TownPrefix = "MINGMOTOWN3.";
        const int MaxTownChars = 45 * 1024 * 1024;

        internal static string EncodeTown(string world, string payload)
        {
            if (!world.StartsWith(SegmentPrefix, StringComparison.Ordinal) || payload.Length > MaxTownChars)
                throw new InvalidDataException("Expected a segmented world and a bounded Town journal");
            return TownPrefix + Digest(TownPrefix, world, payload) + "." + payload + "." + world;
        }

        static Header DecodeTown(string saved)
        {
            int begin = TownPrefix.Length;
            if (saved.Length > MaxEncoded + MaxTownChars + 128 || saved.Length <= begin + 65 ||
                saved[begin + 64] != '.') throw new InvalidDataException("Invalid Town envelope");
            int end = saved.IndexOf('.', begin + 65);
            if (end <= begin + 65 || end - begin - 65 > MaxTownChars)
                throw new InvalidDataException("Invalid Town journal length");
            string payload = saved.Substring(begin + 65, end - begin - 65);
            string world = saved.Substring(end + 1);
            if (!world.StartsWith(SegmentPrefix, StringComparison.Ordinal) ||
                saved.Substring(begin, 64) != Digest(TownPrefix, world, payload))
                throw new InvalidDataException("Invalid Town checkpoint or checksum");
            var header = DecodeSegments(world);
            header.TownData = payload;
            return header;
        }
    }
}
