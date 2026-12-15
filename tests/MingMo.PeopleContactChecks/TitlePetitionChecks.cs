using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using MingMo.Core;
using MingMo.Core.People.LocalContact;

internal static class TitlePetitionChecks
{
    private const string Region = "nanjing", Address = "region:nanjing", Parcel = "nanjing/holding";
    private const string Title = "private:nanjing:land_title", Successor = "private:nanjing:land_heir";
    private const string Petition = "inheritance_petition";
    private static int checks;

    private static void Check(bool condition, string requirement)
    {
        if (!condition) throw new InvalidOperationException(requirement);
        ++checks;
    }

    private static bool IsPetition(Observation note) =>
        note.Topic == Petition && note.Values.S("parcel_id") == Parcel && note.Recipient == Address;

    private static void Evidence(string directory, string name, string text)
    {
        if (directory != null) File.WriteAllText(Path.Combine(directory, name), text);
    }

    internal static void Run(string directory)
    {
        if (directory != null) Directory.CreateDirectory(directory);
        var options = new WorldOptions { StartYear = 1644, Seed = 0, HistoryEnabled = false };
        var ordinary = Game.OpenNew(options);
        var opening = Geography.Create(options);
        var legacy = new Record();
        legacy.Numbers[LandTenure.SyntheticRegionalDeathInheritance] = 1;
        options.Parameters["land"] = legacy;
        // This arm deliberately exercises the opt-in historic replay profile.
        var delivered = Game.Open(options);
        Observation petition = null;
        for (int month = 1; month <= 18 && petition == null; ++month)
        {
            delivered.AdvanceTo(month * 30);
            petition = delivered.State.SignalPools.Values.SingleOrDefault(n => IsPetition(n) && n.Status == "pending");
        }
        Check(petition != null, "The compatibility case never issued a petition.");
        string key = petition.Values.S("case_id");
        long area = petition.Values.N("area"), version = petition.Values.N("expected_version");
        Check(petition.Source == Address && petition.Values.S("from") == Title && petition.Values.S("to") == Successor &&
            petition.Values.S("cause_basis") == "synthetic_regional_death_threshold" && area > 0 && version == 1,
            "The filed subjects must be the existing accounts of the legacy title model.");
        var before = delivered.State;
        var parcel = before.Domains["land"].Rows["parcel/" + Parcel];
        Check(parcel.S("title_owner") == Title && parcel.N("land_units") == area &&
            before.Domains["land"].Rows["case/" + key].S("status") == "pending" &&
            !before.Domains["public"].Rows.ContainsKey("case/" + key), "Proposal, local receipt and filing were conflated.");
        Check(delivered.Recall(Address, before.Month, Petition).All(n => n.Id != petition.Id) &&
            ContactWorldEvidence.Received(petition, Address, before.Day) == null,
            "A published regional petition appeared in the recipient's knowledge before arrival.");

        string common = delivered.Save();
        var held = Game.Restore(common);
        Check(held.Save() == common, "Branches did not start from the same native snapshot.");
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(common))).ToLowerInvariant();
        Evidence(directory, "before-petition-delivery.mms", common);
        held.WithholdStatistic(petition.Id, "withhold-original-title-petition");
        var heldAtStart = held.State;
        Check(heldAtStart.SignalPools[petition.Id].Status == "withheld" &&
            heldAtStart.Domains["land"].Rows["case/" + key].S("status") == "pending" &&
            heldAtStart.Domains["land"].Rows["parcel/" + Parcel].S("title_owner") == Title,
            "Withholding the delivery altered the source filing or existing title.");

        const int lastMonth = 19;
        ordinary.AdvanceTo(lastMonth * 30);
        var standard = ordinary.State;
        var initialTitle = standard.Domains["land"].Rows["parcel/" + Parcel];
        long deaths = standard.Accounts[Region].Deaths, threshold = opening.Regions[Region].N("succession_death_threshold");
        Check(deaths >= threshold && initialTitle.S("title_owner") == Title && initialTitle.N("right_version") == 1 &&
            standard.SignalPools.Values.All(n => !IsPetition(n)) && !standard.Domains["land"].Rows.ContainsKey("case/" + key),
            "Ordinary regional mortality generated a title petition or changed the holding.");
        Check(opening.PrivateHolders[Title].Region == Region && opening.PrivateHolders[Successor].Region == Region &&
            opening.PrivateHolders[Title].Role == "land_title" && opening.PrivateHolders[Successor].Role == "land_heir",
            "The negative lacked its original registered holders.");
        delivered.AdvanceTo(lastMonth * 30);
        held.AdvanceTo(lastMonth * 30);
        var yes = delivered.State;
        var no = held.State;
        var note = yes.SignalPools[petition.Id];
        Check(note.Status == "received" && note.ReceivedMonth > note.SourceMonth &&
            delivered.Recall(Address, note.ReceivedMonth - 1, Petition).All(n => n.Id != note.Id) &&
            delivered.Recall(Address, note.ReceivedMonth, Petition).Any(n => n.Id == note.Id) &&
            held.Recall(Address, lastMonth, Petition).All(n => n.Id != note.Id),
            "The single original message did not determine who could see it at the receiving cutoff.");
        Check(ContactWorldEvidence.Received(note, Address, note.ReceivedMonth * 30) != null &&
            ContactWorldEvidence.Received(note, Title, lastMonth * 30) == null &&
            ContactWorldEvidence.Received(note, Successor, lastMonth * 30) == null &&
            ContactWorldEvidence.Received(note, "region:sichuan", lastMonth * 30) == null,
            "The jurisdiction's receipt was projected as a private holder's or foreign region's own receipt.");
        foreach (var privateHolder in new[] { Title, Successor })
        {
            bool unsupported = false;
            try { delivered.Recall(privateHolder, lastMonth, Petition); }
            catch (ArgumentException) { unsupported = true; }
            Check(unsupported, "A title account unexpectedly had a personal petition address.");
        }
        string beforeLateAttempt = delivered.StateHash();
        bool alreadyReceived = false;
        try { delivered.WithholdStatistic(note.Id, "late-attempt-after-receipt"); }
        catch (InvalidOperationException) { alreadyReceived = true; }
        Check(alreadyReceived && delivered.StateHash() == beforeLateAttempt &&
            delivered.Recall(Address, lastMonth, Petition).Any(n => n.Id == note.Id),
            "Already delivered mail or its original posted consequences could be retracted.");
        var docket = yes.Domains["public"].Rows["case/" + key];
        Check(docket.S("petition_id") == petition.Id && docket.S("claimant") == Successor &&
            docket.S("respondent") == Title && docket.S("parcel_id") == Parcel && docket.N("claimed") == area &&
            docket.N("expected_version") == version && docket.N("filed_month") > note.ReceivedMonth,
            "Court filing lost the addressed parties, holding, version, or received date.");
        int filed = (int)docket.N("filed_month"), accepted = (int)docket.N("accepted_month");
        int decided = (int)docket.N("decided_month"), authorized = (int)docket.N("authorized_month");
        Check(filed < accepted && accepted < decided && decided < authorized &&
            new[] {accepted, decided, authorized}.All(m => yes.Batches[m].OfficeHoursUsed[Region] > 0),
            "Filing, funded hearings, decision and authorization must use separate actual windows.");
        var warrant = yes.SignalPools.Values.Single(n => n.Topic == "inheritance_warrant" && n.Values.Refs.Contains(note.Id));
        var outcome = yes.Batches.Values.SelectMany(b => b.Facts["land"]).Single(f =>
            f.Topic == "inheritance_executed" && f.Subject == key && f.Basis == warrant.Id);
        var after = yes.Domains["land"].Rows["parcel/" + Parcel];
        Check(warrant.Status == "received" && warrant.Values.S("jurisdiction") == docket.S("authorized_controller") &&
            outcome.S("result") == "applied" && outcome.N("executed_month") > warrant.ReceivedMonth &&
            outcome.N("area") == area && after.S("title_owner") == Successor && after.N("right_version") == version + 1,
            "Final title required a received and executed warrant on the actual holding.");
        Check(no.SignalPools[petition.Id].Status == "withheld" && !no.Domains["public"].Rows.ContainsKey("case/" + key) &&
            no.Domains["land"].Rows["case/" + key].S("status") == "pending" &&
            no.SignalPools.Values.All(n => n.Topic != "inheritance_warrant" || !n.Values.Refs.Contains(petition.Id)) &&
            no.Domains["land"].Rows["parcel/" + Parcel].S("title_owner") == Title &&
            no.Domains["land"].Rows["parcel/" + Parcel].N("right_version") == version,
            "Without the petition's actual delivery the court heard or executed the same case.");
        string terminal = held.Save();
        Check(Game.Restore(terminal).Save() == terminal, "Restore revived a withheld petition.");
        Console.WriteLine($"ordinary OpenNew 1644/0 D{standard.Day} deaths={deaths} threshold={threshold} title={Title} v1 petitions=0");
        Console.WriteLine($"explicit legacy D{before.Day} common={hash} parcel={Parcel} area={area} from={Title} to={Successor}");
        Console.WriteLine($"petition={note.Id} M{note.SourceMonth}->M{note.ReceivedMonth} local={Address} holder_mailboxes=unsupported");
        Console.WriteLine("petition text fields=" + string.Join(",", note.Values.Text.Keys) +
            " numbers=" + string.Join(",", note.Values.Numbers.Keys) + " refs=" + string.Join(",", note.Values.Refs));
        Console.WriteLine($"court filed=M{filed} accepted=M{accepted} decided=M{decided} authorized=M{authorized}; warrant received=M{warrant.ReceivedMonth} title applied=M{outcome.N("executed_month")}");
        Console.WriteLine($"withheld D{no.Day} local filing=0 warrant=0 owner={Title} v{version} land proposal=pending");
        Console.WriteLine($"PASS {checks} native title petition checks; no personal filing, proxy mandate, or consent observed");
    }
}
