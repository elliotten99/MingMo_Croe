using System;
using System.Collections.Generic;
using MingMo.Core.People.Living;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private Town town;
        public bool TownInMemory => town != null;

        // The creator retains the audit capability. Normal play only receives
        // the controller's own page, never the private proposal or global log.
        public TownAudit OpenTown(TownOpening input)
        {
            RequireWorldClock();
            if (town != null || ElapsedSeconds != 0 || OpenDayPhase != 0)
                throw new InvalidOperationException("The opening must precede play");
            town = TownHistory.Open(input);
            return new TownAudit(town);
        }

        internal void RestoreTownData(string data)
        {
            RequireWorldClock();
            town = TownHistory.Restore(data, ElapsedSeconds);
        }

        // As with OpenTown, only the host with the full private save holds
        // the audit capability. Restoring through Game does not grant it.
        public static World RestoreTown(string save, out TownAudit audit)
        {
            var world = Game.Restore(save);
            if (world.town == null) throw new System.IO.InvalidDataException("Missing Town opening");
            audit = new TownAudit(world.town);
            return world;
        }

        public IReadOnlyList<string> ReadTownPage() => town.PlayerPage();
        public bool Ask(long input, long player, long to, long obj, string name, string action, long? due = null) =>
            town.Ask(ElapsedSeconds, input, player, to, obj, name, action, due);
        public bool Withdraw(long input, long player) => town.Withdraw(ElapsedSeconds, input, player);
    }
}
