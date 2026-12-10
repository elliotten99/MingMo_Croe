using System;
using System.IO;
using System.Text;
using MingMo.Core;

namespace MingMo.UnityHost
{
    public static class WorldSmoke
    {
        private const int Seed = 7;
        private const int CheckpointDay = 359;
        private const int FinalDay = 720;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public static void Run(string output, string inputSave, string backend, string unityVersion)
        {
            if (string.IsNullOrWhiteSpace(output)) throw new ArgumentException("A smoke output directory is required.");
            Directory.CreateDirectory(output);
            string receipt = Path.Combine(output, "receipt.txt");
            // Exclusive creation prevents a stale success from being mistaken for this run.
            if (File.Exists(receipt)) throw new IOException("Use a fresh smoke output directory.");

            var world = Game.Open(new WorldOptions { Seed = Seed });
            world.AdvanceTo(CheckpointDay);
            string checkpoint = world.Save();
            File.WriteAllText(Path.Combine(output, "day359.mms"), checkpoint, Utf8);

            var direct = Game.Open(new WorldOptions { Seed = Seed });
            direct.AdvanceTo(FinalDay);
            world.AdvanceTo(FinalDay);
            string result = direct.Save();
            if (result != world.Save())
                throw new InvalidDataException("Direct and segmented worlds differ.");

            string input = inputSave == null ? checkpoint : File.ReadAllText(inputSave, Utf8);
            if (input != checkpoint)
                throw new InvalidDataException("Checkpoint does not match this core and scenario.");
            var resumed = Game.Restore(input);
            resumed.AdvanceTo(FinalDay);
            if (result != resumed.Save() || direct.StateHash() != resumed.StateHash())
                throw new InvalidDataException("Direct and restored worlds differ.");

            File.WriteAllText(Path.Combine(output, "day720.mms"), result, Utf8);
            using (var stream = new FileStream(receipt, FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(stream, Utf8))
            {
                writer.WriteLine("unity=" + unityVersion);
                writer.WriteLine("backend=" + backend);
                writer.WriteLine("rules=" + SourceIdentity.Sha256);
                writer.WriteLine("seed=7");
                writer.WriteLine("checkpoint_day=359");
                writer.WriteLine("final_day=720");
                writer.WriteLine("state_sha256=" + direct.StateHash());
            }
        }
    }
}
