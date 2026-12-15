using System.Reflection;
using MingMo.Core;
using MingMo.Core.People.Nature;

internal static class EmploymentEntryChecks
{
    public static void Run()
    {
        int checks=0;
        void Check(bool ok,string message)
        {
            checks++;
            if(!ok)throw new InvalidOperationException(message);
        }

        // Use a detached copy of a real verified arrival and its delivery history.
        var options=new WorldOptions { StartYear=1640,Seed=0 };
        options.Parameters[World.DailyPhaseCheckpointOption]=new Record { Numbers={["enabled"]=1} };
        var world=Game.OpenNew(options,Game.QualificationBaseline);
        var opening=world.State;
        world.AdvanceTo(329);
        var closed=world.State;
        const string region="jianghuai", notice="entry/invitation", business="entry/spinning";
        var flow=closed.FlowPools.Values.Single(t=>t.Kind=="migration" && t.SettledMonth==9 &&
            t.Origin=="nanjing" && t.Destination==region);
        string ticket=flow.Id, holder="arrival/"+Uri.EscapeDataString(ticket);
        var verification=closed.SignalPools.Values.Single(n=>n.Topic=="arrival_verification_result" &&
            n.Values.S("ticket")==ticket);
        Check(flow.People==12 && !closed.Accounts.ContainsKey(holder),"Expected twelve arrivals with no wage account.");
        string Stamp(int day)=> "correspondence-day/"+new string('a',64)+"/"+day;
        var letter=new Observation { Id=notice,Source="region:"+region,Recipient="group:"+holder,
            Topic="regional_trial_invitation",Status="received",SourceMonth=11,DueMonth=11,ReceivedMonth=11,
            BatchId=Stamp(305), Values=new Record { Text={["ticket"]=ticket,["region"]=region,
                ["business_key"]=business,["observation_key"]=business,["unit"]="spinning_period",["task"]=PrivateEmployment.Task,
                ["posting"]="spinning",["verification"]=verification.Id,["received_commit"]=Stamp(306)},
                Numbers={["sent_day"]=305,["due_day"]=306,["received_day"]=306,
                    ["work_day"]=330,["trial_places"]=12,["unit_wage"]=1} } };
        closed.SignalPools.Add(notice,letter);
        closed.Known.Add(string.Join("/",new[]{letter.Recipient,letter.Topic,letter.Source,business}
            .Select(Uri.EscapeDataString)),letter);
        Record Read()=>EmploymentEntry.Project(closed,ticket,notice,330);
        Check(Read().S("reason")=="no_response","A delivery alone volunteered workers.");
        var response=new Record { Text={["ticket"]=ticket,["notice"]=notice,["region"]=region,
            ["task"]=PrivateEmployment.Task,["shift_basis"]="shift/330",["choice"]="trial",["unit"]="spinning_period"},
            Numbers={["day"]=330,["read_day"]=306,["choice_day"]=307,["people"]=2,["task_capable"]=2,["free"]=2,["care"]=0,["public_duty"]=0,["committed"]=0,["travel"]=0} };
        closed.Domains["public"].Rows.Add("employment_trial/"+notice,response);
        var share=Read();
        Check(share.N("people")==2 && share.Refs.Contains(verification.Id) && share.Refs.Contains(notice) &&
            !closed.Accounts.ContainsKey(holder),"Joint volunteers lost before selection: "+share.S("reason"));
        response.Numbers["people"]=12;
        response.Numbers["task_capable"]=2;
        response.Numbers["free"]=2;
        Check(Read().N("people")==0,"Marginal skill and attendance became a joint assignment.");
        response.Numbers["people"]=2;
        foreach(var required in new[]{"task_capable","free"})
        {
            response.Numbers.Remove(required);
            Check(Read().S("reason")=="unknown_subset","Missing joint evidence accepted: "+required);
            response.Numbers[required]=2;
        }
        letter.Values.Numbers["unit_wage"]=0;
        Check(Read().N("people")==0,"Unpaid trial volunteered labour.");
        letter.Values.Numbers["unit_wage"]=1;
        var desk=closed.Domains["public"].Rows;
        var late=desk["arrival_shift_slice/late"]=new Record {Text={["ticket"]=ticket},
            Numbers={["shift_day"]=330,["committed_hours"]=1}};
        Check(Read().S("reason")=="competing_shift","A later booking reused the shift.");
        late.Numbers["shift_day"]=331;
        Check(Read().N("people")==2,"Tomorrow's booking took today's shift.");
        desk.Remove("arrival_shift_slice/late");
        desk["employment_trial/other"]=new Record {Text={["ticket"]=ticket,["choice"]="trial"},
            Numbers={["day"]=330,["people"]=1}};
        Check(Read().N("people")==0,"Competing application silently doubled the ticket.");
        desk.Remove("employment_trial/other");
        foreach(string use in new[]{"care","public_duty","committed","travel"})
        {
            response.Numbers[use]=1;
            Check(Read().N("people")==1,"Ignored existing obligation "+use);
            response.Numbers.Remove(use);
            Check(Read().N("people")==0,"Unknown obligation treated as free "+use);
            response.Numbers[use]=0;
        }
        response.Text["choice"]="refused";
        Check(Read().S("reason")=="refused","An explicit refusal was ignored.");
        response.Text["choice"]="trial";
        letter.Status="withheld";
        Check(Read().S("reason")=="not_heard","A withheld letter created an application.");
        letter.Status="received";
        verification.Status="withheld";
        Check(Read().N("people")==0,"An unconfirmed group acquired standing.");
        verification.Status="received";
        Check(Read().S("share_key")==share.S("share_key"),"Unrelated reads changed the share.");

        const BindingFlags flags=BindingFlags.Static|BindingFlags.NonPublic;
        var bind=typeof(World).GetMethod("BindBeneficiary",flags);
        var valid=typeof(World).GetMethod("ValidBeneficiaries",flags);
        var agreement=new Fact { Topic="employment_agreement",Subject=region,Basis="agreement/330",
            Text={["ticket"]=ticket,["notice"]=notice,["payer"]=region,["task"]=PrivateEmployment.Task,
                ["unit"]="spinning_period",["pay_basis"]="piece",["share_key"]=share.S("share_key")},
            Numbers={["day"]=330,["people"]=2,["unit_wage"]=1} };
        agreement.Refs.AddRange(share.Refs);
        string Bind()=>(string)bind.Invoke(null,new object[]{closed,agreement,share});
        bool Valid()=>(bool)valid.Invoke(null,new object[]{closed,opening});
        int before=closed.Accounts.Count;
        long census=closed.Accounts.Values.Sum(a=>a.People);
        string recipient=Bind();
        agreement.Text["recipient"]=recipient;
        var account=closed.Accounts[recipient];
        Check(Bind()==recipient && closed.Accounts.Count==before+1 && account.People==0 &&
            account.Grain==0 && account.Silver==0 && account.N("beneficiary_count")==2 &&
            closed.Accounts.Values.Sum(a=>a.People)==census,"Opening a share minted assets or population.");
        closed.Day=330;
        closed.Month=11;
        var archive=closed.Batches[11]=new Batch {Month=11,CutoffExclusive=330};
        Check(!Valid(),"Unbacked dynamic account was accepted.");
        var agreements=archive.Facts["employment_agreement"]=new List<Fact>{agreement};
        Check(!Valid(),"A contract lacking its original trial was accepted.");
        var trial=new Fact {Topic="employment_trial",Subject=region,Basis="employment_trial/"+notice,
            Text=response.Text,Numbers=response.Numbers,Refs=response.Refs};
        var trials=archive.Facts["employment_trial"]=new List<Fact>{trial};
        Check(!Valid(),"A volunteer without a delivered application was hired.");
        const string topic="regional_trial_application";
        string replyId=string.Join("/",new[]{topic,"spinning",ticket}.Select(Uri.EscapeDataString));
        var reply=closed.SignalPools[replyId]=new Observation { Id=replyId,Topic=topic,Source=letter.Recipient,
            Recipient=letter.Source,Status="received",SourceMonth=11,DueMonth=11,ReceivedMonth=11,
            BatchId=Stamp(307),Values=new Record {Text={["ticket"]=ticket,["notice"]=notice,["region"]=region,
                ["business_key"]=business,["observation_key"]=notice,["received_commit"]=Stamp(308)},
                Numbers={["sent_day"]=307,["due_day"]=308,["received_day"]=308,["work_day"]=330,["people"]=2},
                Refs={notice,response.S("shift_basis")} } };
        Check(Valid(),"Signed share failed reconstruction.");
        reply.Values.Numbers["people"]=12;
        Check(!Valid(),"Unselected workers borrowed a signed application.");
        reply.Values.Numbers["people"]=2;
        reply.Status="withheld";
        Check(!Valid(),"Withheld application authorized a dynamic right.");
        reply.Status="received";
        reply.Recipient="region:nanjing";
        Check(!Valid(),"Wrong producer acquired an application.");
        reply.Recipient=letter.Source;
        trials.Add(trial);
        Check(!Valid(),"Ambiguous source allowed on restore.");
        trials.RemoveAt(1);
        agreement.Text["payer"]="nanjing";
        Check(!Valid(),"A foreign payer opened a local right.");
        agreement.Text["payer"]=region;
        trial.Text["choice"]="refused";
        Check(!Valid(),"A refusal became a valid grant on restore.");
        trial.Text["choice"]="trial";
        agreements.Add(agreement);
        Check(!Valid(),"Duplicate opening authority accepted.");
        agreements.RemoveAt(1);
        account.People=1;
        Check(!Valid(),"Subaccount counted as extra resident.");
        account.People=0;
        agreement.Numbers["people"]=12;
        Check(!Valid(),"Other ten arrivals acquired the wages.");
        try { Bind(); throw new InvalidOperationException("Excess share was signed."); }
        catch(TargetInvocationException ex) when(ex.InnerException is InvalidOperationException) { checks++; }
        var live=Game.OpenNew(options,Game.EmploymentBaseline);
        live.AdvanceTo(210);
        var arrived=live.State;
        var cargo=arrived.Batches[6].Facts["migration_progress"];
        var student=cargo.Single(r=>r.Subject=="xian" && r.S("kind")=="training");
        var child=cargo.First(r=>r.S("kind")=="dependent" && r.S("destination")=="middle_yangtze");
        foreach(var r in new[]{child,student})
            Check(arrived.Domains["environment"].Rows["incoming_progress/"+r.Basis].N("count")==r.N("count") &&
                arrived.FlowPools[r.S("ticket")].SettledMonth==7,"Migration lost the source cohort.");
        live=Game.Restore(live.Save());
        live.AdvanceTo(240);
        var social=live.State.Domains["environment"].Rows;
        var moved=social.Values.Single(r=>r.S("id")=="arrival/"+child.Basis);
        Check(moved.N("due_month")==child.N("due_month") && moved.S("age_basis")==child.S("age_basis"),
            "Moving reset a child's age.");
        var pupil=social.Values.Single(r=>r.S("id").StartsWith("arrival/"+student.Basis,StringComparison.Ordinal));
        Check(pupil.N("started_month")==student.N("started_month") && pupil.N("remaining")==
            student.N("remaining")-(pupil.S("id").EndsWith("/service8",StringComparison.Ordinal)?1:0),
            "Travel counted as teaching or restarted the apprenticeship.");
        Check(!social.ContainsKey("incoming_progress/"+student.Basis),"A transfer could be consumed a second time.");
        Console.WriteLine($"PASS employment-entry checks={checks} ticket={ticket} arrivals=12 volunteers=2 " +
            $"unlinked=0 census_delta=0 beneficiary={recipient}");
    }
}
