using System.Reflection;
using MingMo.Core;
using Room = System.Collections.Generic.SortedDictionary<string,long>;

// One controlled decision at a time. The public planners see a copy of the
// accounts and mail. World clears against its own balances, holders and receipts.
// Reflection isolates the decision between planning and posting without adding
// a production path for injecting proposals.
sealed class Cut
{
    const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    readonly World world;
    public readonly WorldState State;
    public readonly DomainState Day;
    public readonly Room Routes;
    public readonly Opening Opening;
    T Field<T>(string name) => (T)typeof(World).GetField(name,Hidden).GetValue(world);
    public object Call(string name,params object[] args) =>
        typeof(World).GetMethod(name,Hidden).Invoke(world,BindingFlags.DoNotWrapExceptions,null,args,null);

    public Cut(World world)
    {
        this.world=world;
        State=Field<WorldState>("state");
        Opening=Field<Opening>("opening");
        Day=Field<DomainState>("reservedDay");
        Routes=new Room(Field<Room>("reservedRoadRoom"),StringComparer.Ordinal);
    }

    // The M3 clearing cut consumes the preceding close's membership.
    // Reuse a real M2 partition without importing any balances or mail
    // from that run into the controlled decision.
    static readonly Lazy<Batch> PriorClose=new(() => {
        var simulation=Game.OpenWorld(new WorldOptions { StartYear=1627, Seed=0 });
        simulation.AdvanceTo(60);
        return simulation.State.Batches[2];
    });

    public static Cut Monthly()
    {
        var world=Game.OpenWorld(new WorldOptions { StartYear=1627, Seed=0 });
        world.AdvanceToSecond(1);
        // Keep the opening holders and prepared routes. Stage only the M3
        // decision, with synthetic M1 receipts already read in M2.
        var cut=new Cut(world);
        var prior=PriorClose.Value;
        var membership=prior.Facts["districts"].Where(f=>f.Topic=="district_member").ToList();
        cut.State.Batches.Add(prior.Month,new Batch {
            Id=prior.Id, Month=prior.Month, CutoffExclusive=prior.CutoffExclusive,
            Facts={ ["districts"]=membership }
        });
        cut.State.Month=2;
        cut.State.Day=89;
        return cut;
    }

    public Observation Receive(string topic,string from,string to,Record terms)
    {
        var note=new Observation {
            Id="stat/1/"+topic, Topic=topic, Source="region:"+from, Recipient="region:"+to,
            BatchId="batch/1", SourceMonth=1, ReceivedMonth=2, Status="received", Values=terms
        };
        terms.Numbers["post_sent_day"]=30;
        terms.Numbers["post_received_day"]=52;
        terms.Numbers["post_readable_day"]=53;
        State.SignalPools.Add(note.Id,note);
        Call("RememberPost",State,note);
        return note;
    }

    public void Prepare(string payer,bool absent,bool due)
    {
        var local=Day.Rows["local/"+payer];
        local.Numbers["house_present_light"]=absent?0:10;
        local.Numbers["house_care_pool"]=10;
        local.Numbers["house_care_hold"]=local.Numbers["canal_today"]=0;
        var cash=State.Accounts[payer].Silver;
        if(due)
        {
            var land=State.Domains["land"];
            land.Rows.Add("rent/lease",new Record {
                Text={ ["payer"]=payer, ["region"]=payer, ["payee"]="private:"+payer+":land_title" },
                Numbers={ ["due"]=State.Month, ["assessed"]=cash }
            });
            Call("RegisterRents",State,new DomainPlan { State=land });
        }
        long held=(long)Call("DueCash",State,payer,State.Month+1);
        if(held!=(due?cash:0))throw new InvalidOperationException("Unexpected local rent "+held);
        local.Numbers["due_cash"]=held;
        local.Numbers["available_cash"]=cash-held;
    }

    public MonthInput Input()
    {
        var copy=world.State;
        var input=new MonthInput {
            Day=90, Month=3, MonthOfYear=3, Year=1627, Opening=Opening,
            Options=Field<WorldOptions>("options"), Accounts=copy.Accounts, Known=copy.Known,
            State=Economy.Initial(Opening), Jurisdictions=copy.Jurisdictions,
            RouteRoom=(Room)Call("ServiceRoom",Routes), Policies=copy.Policies
        };
        input.State.Rows["assessment_period"].Numbers["month"]=2;
        return input;
    }

    public void Clear(DomainPlan plan,FlowProposal order,long expected,long grain=0)
    {
        string domain=order.Kind=="investment"?"public":"economy";
        string payer=order.Kind=="trade"?order.Destination:order.Origin;
        plan.Flows.RemoveAll(f=>f!=order);
        var plans=new SortedDictionary<string,DomainPlan>(StringComparer.Ordinal) {
            ["public"]=new(), ["polities"]=new(), ["economy"]=new()
        };
        plans[domain]=plan;
        var draft=(WorldState)Call("Draft");
        draft.Domains[domain]=plan.State;
        var batch=new Batch {
            Id="batch/3", Month=3, Year=1627, MonthOfYear=3, CutoffExclusive=90,
            OpeningBalances=State.Accounts, Policies=State.Policies
        };
        foreach(var pair in plans)batch.Facts[pair.Key]=new List<Fact>(pair.Value.Facts);
        Call("Clear",draft,batch,plans,Routes,new Dictionary<string,long>());
        var prior=State.Batches[batch.Month-1].Facts["districts"];
        foreach(var member in prior)
            if(!batch.Facts["districts"].Single(f=>f.Topic=="district_clearance" &&
                f.Subject==member.S("next_group")).Refs.Contains(member.Subject))
                throw new InvalidOperationException("Missing prior settlement assignment "+member.Subject);
        long paid=State.Accounts[payer].Silver-draft.Accounts[payer].Silver;
        long shipped=State.Accounts[order.Origin].Grain-draft.Accounts[order.Origin].Grain;
        var posted=batch.PostedFlows.Select(id=>draft.FlowPools[id]).ToList();
        if(paid!=expected || shipped!=grain || posted.Count!=(expected>0?1:0) ||
            draft.FlowPools.Count!=State.FlowPools.Count+posted.Count ||
            posted.Any(p=>p.Silver!=expected || p.Grain!=grain || p.Basis!=order.Basis ||
                p.Kind!=order.Kind || p.Purpose!=order.Purpose ||
                p.Origin!=order.Origin || p.Destination!=order.Destination || p.Authorization!=order.Authorization))
            throw new InvalidOperationException($"expected {expected} silver, {grain} grain; posted {paid}, {shipped} in {posted.Count} flow(s)");
        if(order.Kind=="loan" && (draft.Credits.Count!=(paid>0?1:0) ||
            paid>0 && draft.Credits[order.Basis].Request!=State.Known.Values.Single().Id))
            throw new InvalidOperationException("Incorrect loan claim or request");
    }
}
