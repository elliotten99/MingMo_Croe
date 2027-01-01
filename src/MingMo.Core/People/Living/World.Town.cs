using System;
using System.Collections.Generic;
using MingMo.Core.People.Living;
using MingMo.People.Agency.Living;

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
        public bool Ask(long input, long player, long to, long obj, string name, string action,
            long? due = null, Compensation pay = null) =>
            town.Ask(ElapsedSeconds, input, player, to, obj, name, action, due, pay);
        public IReadOnlyList<HearingRecord> ReadTownHearing() => town.PlayerHearing();
        public IReadOnlyList<Operation> ReadTownMethods() => town.PlayerMethods();
        public bool AnswerTownRequest(long input, long player, long request, bool accept) =>
            town.Answer(ElapsedSeconds, input, player, request, accept);
        public IReadOnlyList<long> ReadTownObjects() => town.PlayerObjects();
        public bool InquireTown(long input, long player, long to, long obj, string property) =>
            town.Discuss(ElapsedSeconds, input, player, to, obj, property, true);
        public bool ReportTown(long input, long player, long to, long obj, string property) =>
            town.Discuss(ElapsedSeconds, input, player, to, obj, property, false);
        public bool InspectTown(long input, long player, long obj) =>
            town.Inspect(ElapsedSeconds, input, player, obj);
        public bool WalkTo(long input, long player, long destination) =>
            town.BeginWalk(ElapsedSeconds, input, player, destination);
        public bool TryTownWork(long input, long player, long operation) =>
            town.Act(ElapsedSeconds, input, player, operation);
        public bool Withdraw(long input, long player) => town.Withdraw(ElapsedSeconds, input, player);
    }
}
