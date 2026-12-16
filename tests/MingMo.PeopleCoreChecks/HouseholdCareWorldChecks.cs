using MingMo.Core;

internal static class HouseholdCareWorldChecks
{
    private const string Region="liaodong";
    private const string Source="synthetic_household_care_v1";
    private const string Agreement="controlled_household_care_agreement_v1/";
    private const string Witness="controlled_household_care_witness_v1/";
    private const string Claim="controlled_household_care_claim_v1/";
    private const string Ledger="resident_coverage_household_care/1/";

    private static WorldOptions Options()
    {
        var options=new WorldOptions{StartYear=1640,Seed=0};
        options.Parameters[World.DailyPhaseCheckpointOption]=new Record {Numbers={["enabled"]=1}};
        return options;
    }

    private static World Cases(string negative,string region=Region,bool overlap=false,bool crossMonth=false)
    {
        var options=Options();
        int slot=0;
        int report=crossMonth?59:31;
        int first=crossMonth?61:32;
        int last=first+2;
        foreach(string id in new[]{"A","B"})
        {
            var household="controlled-home-"+id;
            foreach(string role in new[]{"carer","dependent"})
            {
                string person=id+"-"+role;
                options.Parameters.Add(World.SyntheticResidentCoveragePrefix+person,new Record
                {
                    Text={["source"]="synthetic_opening",["region"]=region,["household"]=household,
                        ["presence"]="controlled-presence/"+person,["contact"]="controlled-contact/"+person},
                    Numbers={["slot"]=slot++}
                });
            }
            options.Parameters.Add(Agreement+id,new Record
            {
                Text={["source"]=Source,["region"]=region,["household"]=household,
                    ["caregiver"]=id+"-carer",["dependent"]=id+"-dependent",["signer"]="controlled-family/"+id},
                Numbers={["authorized_day"]=1,["through_day"]=last,["service_month"]=1,["worker_months"]=1,
                    ["revoked_day"]=negative=="revoked" && id=="A"?first:0}
            });
            if(!(negative=="missing" && id=="A"))
                options.Parameters.Add(Witness+id,new Record
                {
                    Text={["source"]=Source,["region"]=region,["household"]=household,
                        ["caregiver"]=id+"-carer",["dependent"]=id+"-dependent",["witness"]="controlled-observer/"+id,
                        ["event"]="controlled-completion/"+id,["agreement"]=Agreement+id},
                    Numbers={["reported_day"]=report,["service_day"]=30,["worker_months"]=1}
                });
        }
        void AddClaim(string key,string household,int day)
        {
            options.Parameters.Add(Claim+key,new Record
            {
                Text={["source"]=Source,["actor"]=household+"-carer",["case"]=household},
                Numbers={["day"]=day}
            });
        }
        AddClaim("A-early","A",report);
        AddClaim("A-first","A",first);
        AddClaim("B-next","B",first+1);
        AddClaim("A-repeat","A",last);
        if(overlap)
        {
            var work=options.Parameters[Agreement+"A"];
            var evidence=options.Parameters[Witness+"A"];
            options.Parameters.Add(Agreement+"reversed",new Record
            {
                Text={["source"]=Source,["region"]=region,["household"]=work.S("household"),
                    ["caregiver"]="A-dependent",["dependent"]="A-carer",["signer"]="controlled-family/reversed"},
                Numbers={["authorized_day"]=1,["through_day"]=last,["service_month"]=1,["worker_months"]=1}
            });
            options.Parameters.Add(Witness+"reversed",new Record
            {
                Text={["source"]=Source,["region"]=region,["household"]=evidence.S("household"),
                    ["caregiver"]="A-dependent",["dependent"]="A-carer",["witness"]="controlled-observer/reversed",
                    ["event"]="controlled-completion/reversed",["agreement"]=Agreement+"reversed"},
                Numbers={["reported_day"]=report,["service_day"]=30,["worker_months"]=1}
            });
            options.Parameters.Add(Claim+"0-reversed",new Record
            {
                Text={["source"]=Source,["actor"]="A-dependent",["case"]="reversed"}, Numbers={["day"]=33}
            });
        }
        var world=Game.OpenNew(options);
        world.AdvanceTo(1);
        long version=0;
        foreach(string person in new[]{"A-carer","A-dependent","B-carer","B-dependent"})
            world.ChangeResidentCoverage(person,"controlled-materialize/"+person,1,version++,true);
        return world;
    }

    internal static void Run(string output)
    {
        var ordinary=Game.OpenNew(Options());
        var successful=Cases("");
        var missing=Cases("missing");
        var revoked=Cases("revoked");
        ordinary.AdvanceTo(34);
        successful.AdvanceTo(30);
        string common=successful.Save();
        successful.AdvanceTo(31);
        var reached=successful.State.Accounts[Region];
        Check(reached.N(Ledger+"received/A/day")==31 &&
            reached.S(Ledger+"claim/A-early")=="awaiting_independent_completion" && reached.N(Ledger+"worker_months")==0,
            "A witnessed report is not a performed or accepted claim at its own receipt cut.");

        var p1=successful.CommitDayPhase(32,"P1",successful.DayPhaseToken());
        string open=successful.Save();
        successful=Game.Restore(open);
        Check(successful.Save()==open && successful.OpenDayPhase==32 &&
            successful.State.Accounts[Region].S(Ledger+"claim/A-first")=="",
            "Restoring P1 cannot expose or commit the household claim early.");
        var p2=successful.CommitDayPhase(32,"P2",p1.ResultToken);
        string committed=successful.Save();
        successful=Game.Restore(committed);
        Check(successful.Save()==committed &&
            successful.CommitDayPhase(32,"P2",p1.ResultToken).ResultToken==p2.ResultToken &&
            successful.State.Accounts[Region].N(Ledger+"worker_months")==1,
            "Restoring or retrying P2 may not use the one original worker-month twice.");
        successful.AdvanceTo(34);
        missing.AdvanceTo(34);
        revoked.AdvanceTo(34);
        var assigned=successful.State.Accounts[Region];
        var missingAccount=missing.State.Accounts[Region];
        var revokedAccount=revoked.State.Accounts[Region];
        Check(assigned.S(Ledger+"claim/A-first")=="fulfilled" &&
            assigned.S(Ledger+"claim/B-next")=="ordinary_care_unavailable" &&
            assigned.S(Ledger+"claim/A-repeat")=="already_fulfilled" &&
            assigned.N(Ledger+"accepted/A/day")==32 &&
            assigned.N(Ledger+"caregiver/A-carer")==1 && assigned.N(Ledger+"caregiver/B-carer")==0 &&
            assigned.N(Ledger+"worker_months")==1,
            "A fulfilled claim must change the next actual application and cannot be claimed twice.");
        Check(missingAccount.S(Ledger+"claim/A-first")=="awaiting_independent_completion" &&
            revokedAccount.S(Ledger+"claim/A-first")=="authority_unavailable" &&
            new[]{missingAccount,revokedAccount}.All(a=>a.S(Ledger+"claim/B-next")=="fulfilled" &&
                a.N(Ledger+"accepted/B/day")==33 && a.N(Ledger+"worker_months")==1),
            "A missing witness or withdrawn authority must leave the same real worker-month available.");
        Check(ordinary.State.Accounts[Region].N(Ledger+"worker_months")==0,
            "The ordinary opening cannot infer household care standing from the regional work total.");

        var expected=ordinary.State.Batches[1];
        foreach(var world in new[]{successful,missing,revoked})
        {
            var b=world.State.Batches[1];
            var social=b.Facts["environment"].Single(f=>f.Topic=="region_social_settled" && f.Subject==Region);
            Check(social.N("care_workers")==1 && social.N("medicine_care_workers")==0 &&
                social.N("public_labor_used")==0 && social.N("productive_workers")==114 &&
                b.Regions[Region].NonfarmWorkers==expected.Regions[Region].NonfarmWorkers &&
                expected.OfficeHoursUsed.SequenceEqual(b.OfficeHoursUsed) &&
                ordinary.Conservation().Numbers.SequenceEqual(world.Conservation().Numbers),
                "Attribution must preserve all real Society, production, public hours and material balances.");
        }

        // A second region has two genuine ordinary-care work months; an
        // incompatible use by the same family is refused before the last is spent.
        const string shared="central_plains";
        var overlapping=Cases("",shared,true);
        overlapping.AdvanceTo(34);
        var overlapAccount=overlapping.State.Accounts[shared];
        var sharedReport=overlapping.State.Batches[1].Facts["environment"].Single(f=>
            f.Topic=="region_social_settled" && f.Subject==shared);
        Check(sharedReport.N("care_workers")-sharedReport.N("medicine_care_workers")==2 &&
            overlapAccount.S(Ledger+"claim/0-reversed")=="conflicting_household_roles" &&
            overlapAccount.S(Ledger+"claim/B-next")=="fulfilled" &&
            overlapAccount.N(Ledger+"worker_months")==2 && overlapAccount.N(Ledger+"caregiver/A-dependent")==0,
            "Being dependent in an allocated work month cannot also claim its remaining care worker-month.");

        var cross=Cases("",crossMonth:true);
        var crossRevoked=Cases("revoked",crossMonth:true);
        cross.AdvanceTo(60);
        var sourceSave=cross.Save();
        cross=Game.Restore(sourceSave);
        Check(cross.State.Accounts[Region].N(Ledger+"worker_months")==0,
            "An original monthly cutoff cannot consume a later household filing.");
        cross.AdvanceTo(63);
        crossRevoked.AdvanceTo(63);
        var originalSource=cross.State.Accounts[Region];
        var revokedSource=crossRevoked.State.Accounts[Region];
        Check(originalSource.N(Ledger+"accepted/A/day")==61 && originalSource.S(Ledger+"claim/B-next")=="ordinary_care_unavailable" &&
            revokedSource.N(Ledger+"accepted/B/day")==62 && revokedSource.S(Ledger+"claim/A-first")=="authority_unavailable" &&
            new[]{originalSource,revokedSource}.All(a=>a.N(Ledger+"worker_months")==1 &&
                a.N("resident_coverage_household_care/2/worker_months")==0),
            "The after-close daily filing must either use its own original source once or leave it to the valid competitor.");

        if(output!=null)
        {
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output,"controlled-before-cases-D30.mms"),common);
            File.WriteAllText(Path.Combine(output,"controlled-D32-P1.mms"),open);
            File.WriteAllText(Path.Combine(output,"controlled-D32-P2.mms"),committed);
            foreach(var (name,world) in new[]{("ordinary",ordinary),("fulfilled",successful),("missing",missing),("revoked",revoked),("overlap",overlapping),("M1-source-D63",cross),("M1-revoked-D63",crossRevoked)})
                File.WriteAllText(Path.Combine(output,name+"-D34.mms"),world.Save());
        }
        Console.WriteLine("Ordinary Liaodong D30: one already-charged Society care worker-month, zero assigned to homes. Controlled D31 evidence -> D32 A fulfills and D33 B cannot; missing or revoked A -> D33 B fulfills. P1/P2 native retry and original public work, productive pool and conservation checked.");
    }

    private static void Check(bool success,string message)
    {
        if(!success)throw new InvalidOperationException(message);
    }
}
