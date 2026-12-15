using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core;

internal static partial class TitleFilingChecks
{
    const string Region = "nanjing", Case = "title-review/fixture", Holder = "private:nanjing:land_title";
    const string Owner = "controlled-holder", Agent = "controlled-proxy", Binding = "binding/controlled-holder", Mandate = "grant/fixture";
    static int checks;
    static void Check(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
        checks++;
    }

    // Only the land record, district and legal account come from the ordinary World.
    // The two persons, limited grant, delivered request and hearing funding are explicit controlled inputs.
    sealed class CaseInput
    {
        internal MonthInput Input;
        internal Observation Mail;
        internal Fact OwnerProof, AgentProof;
        internal Record Parcel;
        internal CaseInput(WorldState normal, Opening opening, bool agent)
        {
            Input = new MonthInput { Month=4, Day=120, Year=1644, MonthOfYear=4, Opening=opening,
                Accounts=normal.Accounts, Jurisdictions=normal.Jurisdictions, State=PublicWorks.Initial(opening) };
            Parcel = new Record();
            foreach (var x in normal.Batches[1].Land[Region].Text) Parcel.Text[x.Key] = x.Value;
            foreach (var x in normal.Batches[1].Land[Region].Numbers) Parcel.Numbers[x.Key] = x.Value;
            Input.Land.Add(Region, Parcel);
            OwnerProof = Proof("title_holder_person", Holder, Binding);
            AgentProof = Proof("title_filing_mandate", Mandate, Mandate);
            AgentProof.Text["issuer"]=Owner;AgentProof.Text["agent"]=Agent;AgentProof.Text["case_id"]=Case;
            AgentProof.Text["operation"]="file_title_review";AgentProof.Refs.Add(Binding);
            Input.PreviousFacts["title_filing_authority"]=new List<Fact>{OwnerProof,AgentProof};
            string actor=agent ? Agent : Owner;
            Mail=new Observation { Id="delivered/request", BatchId="fixture/2", SourceMonth=2, ReceivedMonth=3,
                Status="received", Topic="inheritance_petition", Source="person:"+actor, Recipient="region:"+Region };
            var v=Mail.Values;
            v.Text["case_id"]=v.Text["observation_key"]=Case;v.Text["operation"]="file_title_review";
            v.Text["region"]=Region;v.Text["parcel_id"]=Parcel.S("parcel_id");v.Text["holder"]=Holder;
            v.Text["principal"]=Owner;v.Text["actor"]=actor;v.Text["mode"]=agent?"agent":"self";v.Text["right_kind"]="title";
            v.Text["holder_binding"]=Binding;v.Refs.Add(Binding);
            if(agent){v.Text["mandate"]=Mandate;v.Refs.Add(Mandate);}
            v.Numbers["area"]=2;v.Numbers["expected_version"]=Parcel.N("right_version");v.Numbers["as_of"]=2;
            Input.Known.Add(Mail.Id,Mail);
            string pid=Input.Jurisdictions[Region].Controller;
            var cash=new Observation {Id="fixture/public-funding",Topic="investment_settled",Source="treasury:"+pid,
                Recipient="region:"+Region,SourceMonth=1,ReceivedMonth=2,Status="received"};
            cash.Values.Text["purpose"]="civil_justice";cash.Values.Text["region"]=Region;cash.Values.Text["polity"]=pid;
            cash.Values.Numbers["amount"]=2;Input.Known.Add(cash.Id,cash);
            Input.Accounts = new SortedDictionary<string,Account>(normal.Accounts,StringComparer.Ordinal);
            Input.Accounts[Region] = new Account { People=normal.Accounts[Region].People, QualifiedServiceWorkers=1 };
        }

        Fact Proof(string topic,string subject,string basis)
        {
            var f=new Fact {Topic=topic,Subject=subject,Basis=basis};
            f.Text["principal"]=Owner;f.Text["holder"]=Holder;f.Text["region"]=Region;
            f.Text["right_kind"]="title";f.Text["parcel_id"]=Parcel.S("parcel_id");
            f.Numbers["as_of"]=3;f.Numbers["right_version"]=Parcel.N("right_version");f.Numbers["share"]=3;
            f.Numbers["from_month"]=1;f.Numbers["through_month"]=9;f.Numbers["revoked_month"]=0;
            return f;
        }

        internal DomainPlan Run(int month)
        {
            Input.Month=month;Input.Day=30*month;
            var output=PublicWorks.Plan(Input);Input.State=output.State;return output;
        }
        internal void Refresh(int month) { OwnerProof.Numbers["as_of"]=AgentProof.Numbers["as_of"]=month-1; }
        internal Record Row => Input.State.Rows["case/"+Case];
    }

    internal static void Run()
    {
        var options=new WorldOptions {StartYear=1644,Seed=0,HistoryEnabled=false};
        var world=Game.Open(options); world.AdvanceTo(30);var state=world.State;var opening=Geography.Create(options);
        Check(state.Batches[1].Land[Region].S("title_owner")==Holder && opening.PrivateHolders[Holder].Region==Region &&
            !state.SignalPools.Values.Any(n=>n.Source.StartsWith("person:",StringComparison.Ordinal) && n.Topic=="inheritance_petition"),
            "Ordinary source expected a real title and no personal filing.");
        CaseInput Sample(bool agent=true) => new CaseInput(state,opening,agent);

        foreach(bool viaAgent in new[]{false,true})
        {
            var c=Sample(viaAgent);var filed=c.Run(4);
            Check(c.Row.S("stage")=="filed" && c.Row.S("holder_binding")==Binding && c.Row.S("petition_id")==c.Mail.Id &&
                filed.OfficeHoursUsed[Region]==0 && filed.Facts.Count(f=>f.Topic=="civil_case_filed" && f.Basis==Case)==1,
                "Filing must precede paid intake.");
            c.Refresh(5);var heard=c.Run(5);
            Check(c.Row.S("stage")=="accepted" && heard.OfficeHoursUsed[Region]==1 &&
                heard.State.Rows[Region].N("justice_credits")==1 && heard.State.Rows[Region].N("justice_spent")==1,
                "Current standing and an actual funded officer must buy exactly one intake.");
            c.Refresh(6);var held=c.Run(6);
            Check(held.OfficeHoursUsed[Region]==0 && c.Row.N("awarded")==0 && held.State.Rows[Region].N("justice_spent")==1 &&
                !held.Signals.Any(s=>s.Topic=="inheritance_warrant") && !held.Facts.Any(f=>f.Topic=="civil_case_filed" && f.Basis==Case),
                "Replayed mail or a filing alone generated a second hearing or a disposition.");
        }

        void Reject(string reason, Action<CaseInput> change)
        {
            var c=Sample();change(c);var result=c.Run(4);
            Check(!result.State.Rows.ContainsKey("case/"+Case) && result.OfficeHoursUsed[Region]==0,reason);
        }
        Reject("Own asserted fields are not standing.", c=>c.Input.PreviousFacts.Clear());
        Reject("A regional sender assumed a person's authority.", c=>c.Mail.Source="region:"+Region);
        Reject("Undelivered notice.",c=>c.Mail.Status="pending");
        Reject("Same-cut delivery became prior knowledge.",c=>c.Mail.ReceivedMonth=4);
        Reject("Misdirected mail.",c=>c.Mail.Recipient="region:xian");
        Reject("Wrong actor.",c=>c.Mail.Source="person:other");
        Reject("Kin is not agency.",c=>{c.AgentProof.Text["agent"]="other";c.Mail.Values.Text["kin"]="child";});
        Reject("A transferable account alias is not a personal binding.",c=>c.OwnerProof.Text["holder"]="other");
        Reject("Revoked binding.",c=>c.OwnerProof.Numbers["revoked_month"]=3);
        Reject("Authority acquired after dispatch.",c=>c.AgentProof.Numbers["from_month"]=3);
        Reject("The grant predates the owner's binding.",c=>c.OwnerProof.Numbers["from_month"]=2);
        Reject("A different grant cannot replace the cited instrument.",c=>c.AgentProof.Basis="other-grant");
        Reject("Wrong grant issuer.",c=>c.AgentProof.Text["issuer"]=Agent);
        Reject("Wrong case.",c=>c.AgentProof.Text["case_id"]="other");
        Reject("Wrong requested title version.",c=>c.Mail.Values.Numbers["expected_version"]++);
        Reject("Wrong region.",c=>c.AgentProof.Text["region"]="xian");
        Reject("Wrong parcel.",c=>c.AgentProof.Text["parcel_id"]="other");
        Reject("Different property right.",c=>c.AgentProof.Text["right_kind"]="operating");
        Reject("Different action.",c=>c.AgentProof.Text["operation"]="survey_register");
        Reject("Requested share exceeds mandate.",c=>c.AgentProof.Numbers["share"]=1);
        Reject("Narrated successor cannot obtain a writ from this check.",c=>c.Mail.Values.Text["to"]="some-successor");
        Reject("Current title holder changed.",c=>c.Parcel.Text["title_owner"]="private:nanjing:land_heir");
        Reject("All regional land was substituted for the holding.",c=>c.Parcel.Numbers["case_land_units"]=1);
        Reject("Previous or ambiguous principal binding.",c=>c.Input.PreviousFacts["title_filing_authority"].Add(c.OwnerProof));
        Reject("Public receives no current holding in ordinary inputs.",c=>c.Input.Land.Clear());

        void Pending(string reason,Action<CaseInput> change)
        {
            var c=Sample();c.Run(4);c.Refresh(5);change(c);
            var result=c.Run(5);
            Check(c.Row.S("stage")=="filed" && result.OfficeHoursUsed[Region]==0 && result.State.Rows[Region].N("justice_credits")==2,reason);
        }
        Pending("Revocation between filing and hearing.",c=>c.AgentProof.Numbers["revoked_month"]=5);
        Pending("Expired mandate at hearing.",c=>c.AgentProof.Numbers["through_month"]=4);
        Pending("Changed title version.",c=>c.Parcel.Numbers["right_version"]++);
        Pending("Stale read of the register.",c=>c.AgentProof.Numbers["as_of"]=3);
        Pending("Hearing still needs an available officer.",c=>c.Input.Accounts[Region].QualifiedServiceWorkers=0);
        var unfunded=Sample();unfunded.Input.Known.Remove("fixture/public-funding");unfunded.Run(4);unfunded.Refresh(5);
        Check(unfunded.Run(5).OfficeHoursUsed[Region]==0 && unfunded.Row.S("stage")=="filed","Unfunded hearing.");
        Console.WriteLine($"PASS {checks} title-filing checks; ordinary registered holder, controlled self/agency and funded intake");
    }
}
