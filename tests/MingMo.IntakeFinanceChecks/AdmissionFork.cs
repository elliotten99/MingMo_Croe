using System.Text.Json;
using MingMo.Core;

// Make one bounded negative control from a real checkpoint using the World experiment API.
internal static class AdmissionFork
{
    internal static void Write(string source, string intervention, string target, int month, string output)
    {
        string saved = File.ReadAllText(source);
        var world = Game.Restore(saved);
        if (world.State.Day != (month - 1) * 30)
            throw new ArgumentException("Use the completed month immediately before departure");
        string before = world.StateHash();
        string key = $"reception-review/{month}/{intervention}/{target}";
        long? places = null;
        switch (intervention)
        {
            case "passage":
                world.SuspendMigrationPassageForExperiment(target, month, key);
                break;
            case "room":
                var stock = world.State.Assets[target + "/housing"];
                places = stock.UsableCapacity - world.State.Accounts[target].People;
                if (places <= 0) throw new ArgumentException("No measured vacant capacity to reserve");
                world.ReserveHousingRoomForExperiment(target, places.Value, month, key);
                break;
            default:
                throw new ArgumentException("Choose passage or room");
        }
        string checkpoint = world.Save();
        if (Game.Restore(checkpoint).Save() != checkpoint)
            throw new InvalidDataException("Single intervention does not survive a native round trip");
        using (var stream = new StreamWriter(new FileStream(output, FileMode.CreateNew, FileAccess.Write)))
            stream.Write(checkpoint);
        Console.WriteLine(JsonSerializer.Serialize(new { rules = SourceIdentity.Sha256, before, month,
            intervention, target, places, key }));
    }
}
