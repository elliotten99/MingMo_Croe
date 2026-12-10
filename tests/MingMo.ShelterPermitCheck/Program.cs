using System.Text.Json;
using System.Text.Json.Nodes;
using MingMo.Core;

namespace MingMo.ShelterPermitCheck;

internal static class Program
{
    const string Region = "lingnan", Local = "region:lingnan", CutKey = "hold-local-reception-at-51";
    const string Rule = "226453a96e35e65e5aa83446dfc86261392d0a90b018f5057266318972c08186";
    const int Issue = 51, End = 60;
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    sealed record Payment(string Pool, int Debited, int Settled, long Silver, string Basis);
    sealed record Shift(int Month, string Assignment, long LaborMonth, long Worked, long GrantUsed,
        long OfficeHours, long ResidentPlaces, string OriginalHousingReport, string ReviewedHousingReport,
        string GrantReturn, string FundingPool, string CrewRecord, string Permit);
    sealed record Entry(int Month, long Displaced, long Kin, long Unhoused, long Housed, long Admitted,
        long Released, string AdmissionPermit, string SourceReport, long KnownHoused, long KnownAdmitted,
        long KnownReleased, string KnownPermit);
    sealed record Trace(string Digest, string Target, string Status, int Received, int UpperReceived,
        Payment[] Payments, Shift[] Shifts, Entry[] Months);

    static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    static World Run(bool withhold)
    {
        var options = new WorldOptions { StartYear = 1640, Seed = 0, Shock = true,
            HistoryEnabled = true, Profile = "jianghuai_shallow_storage" };
        foreach (string key in new[] { "outcome_feedback", "building_assets", "repair_procurement", "cabinet_opportunity" })
        {
            options.Parameters[key] = new Record();
            options.Parameters[key].Numbers["enabled"] = key == "cabinet_opportunity" ? 0 : 1;
        }
        options.Parameters["repair_procurement"].Text["mode"] = "purchase";
        var world = Game.Open(options);
        world.AdvanceTo(Issue * 30);
        var permit = Report(world.State, Issue, "local_recovery_return", Local);
        Require(permit.Status == "pending" && permit.Values.N("resident_places") == 1,
            "The target is not a real pending one-place local permit");
        if (withhold) world.WithholdStatistic(permit.Id, CutKey);
        world.AdvanceTo(End * 30);
        return world;
    }

    static Observation Report(WorldState s, int month, string topic, string address) =>
        s.SignalPools.Values.Single(n => n.Source == Local && n.Recipient == address &&
            n.SourceMonth == month && n.Topic == topic);

    static Shift VerifyWork(WorldState s, int month, Fact job)
    {
        var issued = Report(s, month, "local_recovery_return", Local);
        var original = s.SignalPools[job.S("resident_report")];
        var reviewed = s.SignalPools[job.S("rechecked_housing_report")];
        foreach (var report in new[] { original, reviewed })
            Require(report.Source == Local && report.Recipient == Local && report.Topic == "regional_return" &&
                report.Status == "received" && report.ReceivedMonth < month && report.Values.N("unsheltered") > 0 &&
                job.Refs.Contains(report.Id), "Unseen or unrelated housing demand");
        int labor = checked((int)job.N("labor_month"));
        Require(original.ReceivedMonth < labor - 1 && reviewed.SourceMonth > original.SourceMonth,
            "The county must see demand before scheduling and then recheck it");
        var crew = s.Batches[labor].Facts["environment"].Single(f => f.Topic == "region_social_settled" && f.Subject == Region);
        string crewRef = crew.Topic + "/" + crew.Subject + "/" + labor;
        Require(labor + 1 == month && job.N("workers_used") == 1 &&
            crew.N("public_labor_used") >= job.N("workers_used") && job.Refs.Contains(crewRef),
            "The shift lacks prior actual work");
        Require(s.Batches[month].OfficeHoursUsed[Region] >= job.N("office_hours") && job.N("office_hours") == 1,
            "No qualified local desk time was charged");
        var arrived = job.Refs.Where(s.SignalPools.ContainsKey).Select(id => s.SignalPools[id])
            .Single(n => n.Topic == "relief_arrived" && n.Source == "treasury:ming" && n.Recipient == Local);
        var pool = arrived.Values.Refs.Where(s.FlowPools.ContainsKey).Select(id => s.FlowPools[id])
            .Single(p => p.Kind == "relief" && p.Destination == Region && p.Purpose == "recovery_service");
        Require(arrived.Status == "received" && arrived.ReceivedMonth < month && pool.Status == "settled" &&
            s.Batches[pool.SettledMonth].SettledFlows.Contains(pool.Id) && job.Refs.Contains(pool.Id) &&
            pool.Silver >= job.N("grant_sessions") && job.N("grant_sessions") == 1,
            "Permit has no consumed grant linked to an actually settled pool");
        Require(job.N("resident_places") == 1 && issued.Values.N("hosting_places") == job.N("reception_units") &&
            issued.Values.N("resident_places") == job.N("resident_places") &&
            job.Refs.All(issued.Values.Refs.Contains), "Permit differs from completed work");
        return new Shift(month, job.Basis, labor, job.N("workers_used"), job.N("grant_sessions"),
            job.N("office_hours"), job.N("resident_places"), original.Id, reviewed.Id, arrived.Id, pool.Id, crewRef, issued.Id);
    }

    static Trace Observe(World w, bool withheld)
    {
        var s = w.State;
        var local = Report(s, Issue, "local_recovery_return", Local);
        var upper = Report(s, Issue, "local_recovery_return", "polity:ming");
        Require(s.Month == End && s.Interventions.Count == (withheld ? 1 : 0), "Unexpected endpoint or extra intervention");
        if (withheld) {
            var cut = s.Interventions.Single();
            Require(cut.Day == Issue * 30 && cut.Key == CutKey && cut.PoolId == local.Id, "Wrong cutoff or target");
        }
        Require(local.Status == (withheld ? "withheld" : "received") &&
            local.ReceivedMonth == (withheld ? 0 : Issue + 1) && upper.Status == "received",
            "Only local delivery may change");
        var payments = s.FlowPools.Values.Where(p => p.Origin == "treasury:ming" && p.Destination == Region &&
                p.Kind == "relief" && p.Purpose == "recovery_service" && p.Status == "settled")
            .OrderBy(p => p.SettledMonth).ThenBy(p => p.Id, StringComparer.Ordinal)
            .Select(p => new Payment(p.Id, p.StartMonth, p.SettledMonth, p.Silver, p.Basis)).ToArray();
        var shifts = s.Batches.Values.SelectMany(b => b.Facts["public"]
                .Where(f => f.Topic == "local_recovery_completed" && f.Subject == Region && f.N("resident_places") > 0)
                .Select(f => VerifyWork(s, b.Month, f))).ToArray();
        var months = new List<Entry>();
        foreach (var b in s.Batches.Values.Where(b => b.Month >= Issue))
        {
            var balance = b.Facts["economy"].Single(f => f.Topic == "regional_shelter_balance" && f.Subject == Region);
            var office = Report(s, b.Month, "local_recovery_return", Local).Values;
            var source = s.SignalPools[office.S("housing_report")];
            Require(source.Status == "received" && source.ReceivedMonth < b.Month && source.Topic == "regional_return" &&
                source.Source == Local && source.Recipient == Local && source.Values.N("service_admitted") == office.N("reported_service_admitted") &&
                source.Values.N("service_released") == office.N("reported_service_released") &&
                source.Values.N("service_hosted") == office.N("reported_service_hosted"),
                "Office lodging return disagrees with previously delivered local observation");
            string knownPermit = office.S("reported_service_receipt");
            if (knownPermit.Length > 0) Require(source.Values.Refs.Contains(knownPermit) && office.Refs.Contains(knownPermit),
                "Lodging feedback lost its permit reference");
            Require(balance.N("displaced") == balance.N("kin_hosted") + balance.N("service_hosted") + balance.N("unsheltered"),
                "Regional housing partition does not balance");
            months.Add(new Entry(b.Month, balance.N("displaced"), balance.N("kin_hosted"), balance.N("unsheltered"),
                balance.N("service_hosted"), balance.N("service_admitted"), balance.N("service_released"),
                balance.S("service_receipt"), source.Id, office.N("reported_service_hosted"),
                office.N("reported_service_admitted"), office.N("reported_service_released"), knownPermit));
        }
        return new Trace(w.SnapshotDigest, local.Id, local.Status, local.ReceivedMonth, upper.ReceivedMonth,
            payments, shifts, months.ToArray());
    }

    static void Compare(Trace paid, Trace cut)
    {
        Require(paid.Target == cut.Target && paid.UpperReceived == cut.UpperReceived &&
            paid.Payments.SequenceEqual(cut.Payments) && paid.Shifts.SequenceEqual(cut.Shifts),
            "Withholding delivery changed the actual funding, work, issuance or other recipient");
        Require(paid.Payments.Select(p => (p.Settled, p.Silver)).SequenceEqual(new[] { (47, 2L), (48, 3L), (49, 3L) }) &&
            paid.Shifts.Select(x => x.Month).SequenceEqual(new[] { 51, 58 }), "Changed funding or issuance in the pinned scenario");
        var usedPool = paid.Payments.Single(p => p.Pool == paid.Shifts[0].FundingPool);
        Require(usedPool.Debited == 46 && paid.Shifts.All(f => f.FundingPool == usedPool.Pool) &&
            paid.Shifts.Sum(f => f.GrantUsed) == usedPool.Silver, "Two shifts have no shared fully funded two-silver source");
        Entry M(Trace t, int m) => t.Months.Single(x => x.Month == m);
        Require(M(paid,51).Housed == 0 && M(paid,52).Housed == 0 && M(cut,51).Housed == 0 && M(cut,52).Housed == 0,
            "Booked lodging before the permit could be acted on");
        var a = M(paid,53); var b = M(cut,53);
        Require(a.Displaced == 2 && b.Displaced == 2 && a.Kin == b.Kin && a.Admitted == 1 && b.Admitted == 0 &&
            a.Housed == 1 && b.Housed == 0 && a.Unhoused == 1 && b.Unhoused == 2 && a.AdmissionPermit == paid.Target,
            "Holding the local permit did not isolate one actual admission");
        Require(M(paid,54).Released == 1 && M(cut,54).Released == 0 && M(paid,54).KnownHoused == 0 &&
            M(paid,55).KnownHoused == 1 && M(paid,55).KnownAdmitted == 1 && M(paid,55).KnownPermit == paid.Target &&
            M(cut,55).KnownHoused == 0 && M(cut,55).KnownAdmitted == 0 && M(paid,56).KnownReleased == 1 &&
            M(cut,56).KnownReleased == 0, "Office did not see the actual delayed admission and release");
        Require(M(paid,60).Admitted == 1 && M(cut,60).Admitted == 1 &&
            M(paid,60).AdmissionPermit == paid.Shifts[1].Permit && M(cut,60).AdmissionPermit == paid.Shifts[1].Permit &&
            paid.Shifts[1].Permit != paid.Target, "Withholding the first permit affected an independent later permit");
    }

    static int Main(string[] args)
    {
        if (args.Length != 2 || (args[0] != "verify" && args[0] != "replay"))
        {
            Console.Error.WriteLine("Usage: MingMo.ShelterPermitCheck verify|replay EVIDENCE_DIRECTORY");
            return 2;
        }
        try
        {
            Require(Rule == SourceIdentity.Sha256, "This scenario requires rules " + Rule);
            string dir = Path.GetFullPath(args[1]);
            bool replay = args[0] == "replay";
            string[] saves = { Path.Combine(dir, "delivered.save"), Path.Combine(dir, "withheld.save") };
            string evidence = Path.Combine(dir, "permit-evidence.json");
            if (!replay) {
                Directory.CreateDirectory(dir);
                Require(!saves.Append(evidence).Any(File.Exists), "Choose a new evidence directory");
            }
            var traces = new Trace[2];
            var snapshots = new string[2];
            for (int i = 0; i < 2; i++) {
                string saved = replay ? File.ReadAllText(saves[i]) : null;
                var w = replay ? Game.Restore(saved) : Run(i == 1);
                traces[i] = Observe(w, i == 1);
                snapshots[i] = w.Save();
                if (replay) Require(saved == snapshots[i], "Replay did not reproduce the canonical save");
            }
            Compare(traces[0], traces[1]);
            string report = JsonSerializer.Serialize(new { Rule, Delivered = traces[0], Withheld = traces[1] }, Json);
            if (replay) Require(JsonNode.DeepEquals(JsonNode.Parse(report), JsonNode.Parse(File.ReadAllText(evidence))),
                "Replayed audit differs from recorded evidence");
            else {
                for (int i = 0; i < 2; i++) File.WriteAllText(saves[i], snapshots[i]);
                File.WriteAllText(evidence, report);
            }
            Console.WriteLine($"{args[0]} passed: {evidence}\nDelivered {traces[0].Digest}\nWithheld  {traces[1].Digest}");
            return 0;
        }
        catch (Exception ex) {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }
}
