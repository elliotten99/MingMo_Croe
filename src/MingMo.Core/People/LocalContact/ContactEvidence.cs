using System;

namespace MingMo.Core.People.LocalContact
{
    public enum ContactLevel { L0, L1, L2, L3, L4 }
    public enum ContactActivity { Dormant, EventDriven, Nearby }
    // Near and Away are site-specific approach and exit bounds supplied by the
    // authority. Rendering distance and a proposed itinerary cannot supply either.
    public enum Presence { Travelling, Near, Present, Away }
    public enum Interaction { Meeting, InPersonTrade, JointWork, PersonalAid, DirectDispute, SustainedCorrespondence, SharedLifeOrResponsibility }

    // A query for one locality and (optionally) one identified participant.
    // Day is the committed World day. A caller may certify dependency coverage
    // only after checking pending cases, obligations, transit and external links.
    public sealed class ContactScope
    {
        public string Region, Place, Subject, Observer;
        public ContactLevel Level;
        public int Day, LastConversionDay, MergeDelayDays;
        public bool RegionActive, IndividualSubject, MergeDependenciesChecked;
    }

    public sealed class ContactEvidence
    {
        internal enum Kind { Position, Encounter, KeyRole, Pending, Closed, AccountDebt, Notice, RegionArrival }
        internal readonly Kind Type;
        internal readonly string Source, Actor, Other, Region, Place;
        internal readonly int Day, DueDay;
        internal readonly Presence Position;
        internal readonly Interaction Interaction;

        private ContactEvidence(Kind kind, string source, string actor, int day, string other = null,
            string region = null, string place = null, int dueDay = -1, Presence position = default,
            Interaction interaction = default)
        {
            if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(actor) || day < 0)
                throw new ArgumentException("A committed source, participant and day are required.");
            Type=kind; Source=source; Actor=actor; Day=day; Other=other; Region=region; Place=place;
            DueDay=dueDay; Position=position; Interaction=interaction;
        }

        internal bool SameRecord(ContactEvidence e) =>
            Type==e.Type && Actor==e.Actor && Other==e.Other && Region==e.Region && Place==e.Place &&
            Day==e.Day && DueDay==e.DueDay && Position==e.Position && Interaction==e.Interaction;

        // These factories consume World-validated records, never proposals, map
        // selections, screen distance or an observation purporting to be a meeting.
        public static ContactEvidence AtPlace(string source, string actor, string region, string place,
            int day, Presence position)
        {
            if (string.IsNullOrWhiteSpace(region) || string.IsNullOrWhiteSpace(place) ||
                !Enum.IsDefined(typeof(Presence), position))
                throw new ArgumentException("Position needs a named interaction site and stage.");
            return new ContactEvidence(Kind.Position,source,actor,day,region:region,place:place,position:position);
        }

        internal static bool NeedsSharedSite(Interaction interaction) =>
            interaction!=Interaction.SustainedCorrespondence && interaction!=Interaction.SharedLifeOrResponsibility;

        public static ContactEvidence Completed(string source, string actor, string other,
            int day, Interaction interaction, string region = null, string place = null)
        {
            if (string.IsNullOrWhiteSpace(other) || actor==other || !Enum.IsDefined(typeof(Interaction),interaction))
                throw new ArgumentException("A completed interaction needs two distinct participants.");
            if (NeedsSharedSite(interaction) && (string.IsNullOrWhiteSpace(region) || string.IsNullOrWhiteSpace(place)))
                throw new ArgumentException("A meeting needs its actual site.");
            return new ContactEvidence(Kind.Encounter,source,actor,day,other,region,place,interaction:interaction);
        }

        public static ContactEvidence KeyWorldRole(string source, string participant, int day) =>
            new ContactEvidence(Kind.KeyRole,source,participant,day);

        // An outstanding obligation or other external reference, e.g. a pending case.
        // It remains a blocker until its owner supplies the corresponding resolution.
        public static ContactEvidence OpenDependency(string source, string participant, int snapshotDay, int dueDay = -1)
        {
            if(dueDay < -1) throw new ArgumentOutOfRangeException(nameof(dueDay));
            return new ContactEvidence(Kind.Pending,source,participant,snapshotDay,dueDay:dueDay);
        }

        public static ContactEvidence ResolvedDependency(string source,string participant,string dependency,int day)
        {
            if(string.IsNullOrWhiteSpace(dependency))throw new ArgumentException("A resolution must identify its obligation.");
            return new ContactEvidence(Kind.Closed,source,participant,day,other:dependency);
        }

        internal static ContactEvidence HolderDebt(string source,string holder,int day,int dueDay) =>
            new ContactEvidence(Kind.AccountDebt,source,holder,day,dueDay:dueDay);

        internal static ContactEvidence Delivered(string source, string recipient, int day) =>
            new ContactEvidence(Kind.Notice,source,recipient,day);

        internal static ContactEvidence ArrivedInRegion(string source, string region, int day) =>
            new ContactEvidence(Kind.RegionArrival,source,region,day,region:region);
    }

    public sealed class ContactDecision
    {
        public ContactLevel RequestedLevel { get; internal set; }
        public ContactActivity Activity { get; internal set; }
        public bool RequestRegionActivation { get; internal set; }
        public bool PrewarmSite { get; internal set; }
        public bool WakeForDeadline { get; internal set; }
        public bool MayRequestMergeAudit { get; internal set; }
        public System.Collections.Generic.IReadOnlyList<string> Sources { get; internal set; }
    }
}
