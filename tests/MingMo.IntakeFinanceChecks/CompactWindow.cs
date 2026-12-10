using System.Text.Json;
using MingMo.Core;

// Observe the original two inboxes before each cutoff and their real decisions afterwards.
// This probe does not simulate policy or grant additional knowledge to either participant.
internal static class CompactWindow
{
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };

    private static object Inbox(World w, Opening map, string actor, int month)
    {
        var reports = w.View("polity:" + actor).Where(n => n.Status == "received" &&
            n.ReceivedMonth > n.SourceMonth && n.ReceivedMonth < month).ToList();
        var areas = reports.Where(n => n.Topic == "regional_return" && month - n.SourceMonth <= 5 &&
            n.Source == "region:" + n.Values.S("region") && map.Regions.ContainsKey(n.Values.S("region")));
        return new {
            budget_reports = reports.Where(n => n.Topic == "treasury_statement" &&
                n.Source == "treasury:" + actor && month - n.SourceMonth <= 3)
                .Select(n => new { n.Id, n.SourceMonth, n.ReceivedMonth, spendable=n.Values.N("available_silver") }).ToArray(),
            areas = areas.Select(n => new {n.Id, n.SourceMonth, n.ReceivedMonth,
                region=n.Values.S("region"), controller=n.Values.S("controller"),
                grain=n.Values.N("grain"), need=n.Values.N("need"), food_need=n.Values.N("food_need"),
                shared_claim=map.Regions[n.Values.S("region")].Claimants.Count>1 &&
                    map.Regions[n.Values.S("region")].Claimants.Contains(actor)}).ToArray(),
            local_recovery = reports.Where(n => n.Topic=="local_recovery_return" &&
                month - n.SourceMonth <= 4 && n.Values.N("recovery_need")>0)
                .Select(n => new {n.Id, n.SourceMonth, n.ReceivedMonth, need=n.Values.N("recovery_need")}).ToArray(),
            alignments = reports.Where(n => n.Topic=="civil_alignment" && month - n.SourceMonth <= 5 &&
                n.Values.N("strategic_pressure")>0)
                .Select(n => new {n.Id, n.SourceMonth, n.ReceivedMonth, region=n.Values.S("region"),
                    pressure=n.Values.N("strategic_pressure")}).ToArray(),
            replies=reports.Where(n => n.Topic=="diplomatic_reply" && month-n.SourceMonth<=6)
                .Select(n => new {n.Id,n.Source,n.SourceMonth,n.ReceivedMonth,decision=n.Values.S("decision"),
                    until=n.Values.N("until")}).ToArray()
        };
    }

    public static void Write(string savePath, string replyId, int through, string destination)
    {
        var saved=File.ReadAllText(savePath).Trim();
        var options=WorldSave.ReadOptions(saved);
        var map=Geography.Create(options);
        var world=Game.Restore(saved);
        var before=world.State;
        if(!before.SignalPools.TryGetValue(replyId,out var reply) || reply.Topic!="diplomatic_reply" ||
           (reply.Status!="pending" && reply.Status!="withheld") ||
           reply.Values.S("decision")!="agree" || reply.SourceMonth!=before.Month ||
           through<=before.Month || through-before.Month>48)
            throw new ArgumentException("Supply a pending or withheld compact reply at its real checkpoint.");
        if(!reply.Source.StartsWith("polity:",StringComparison.Ordinal) ||
           !reply.Recipient.StartsWith("polity:",StringComparison.Ordinal))
            throw new ArgumentException("Expected two polity addresses.");
        string[] actors={reply.Source.Substring(7),reply.Recipient.Substring(7)};
        var rows=new List<object>();
        for(int m=before.Month+1;m<=through;m++)
        {
            var inbox=actors.ToDictionary(id=>id,id=>Inbox(world,map,id,m));
            world.AdvanceTo(checked(30*m));
            var state=world.State;
            var b=state.Batches[m];
            var cabinets=new List<object>();
            foreach(var actor in actors)
            {
                var peer=actors.Single(id=>id!=actor);
                var domain=state.Domains["polities"];
                domain.Rows.TryGetValue("relation/"+actor+"/"+peer,out var relation);
                var office=domain.Rows["cabinet/"+actor];
                var plan=b.Facts["polities"].SingleOrDefault(f=>f.Topic=="aggregate_cabinet_plan" && f.Subject==actor);
                cabinets.Add(new {
                    actor,peer,goal=map.Polities[actor].S("priority"),inbox=inbox[actor],
                    budget=plan?.N("budget"),outstanding=plan?.N("outstanding"),reserve=map.Polities[actor].N("reserve"),
                    read_reply=relation?.S("read_reply"), truce_until=relation?.N("truce_until"),
                    posture=office.S("strategic_posture"),last_order=office.N("last_order"),last_target=office.S("last_target"),
                    physical_orders=b.Provisions.Where(p=>p.Polity==actor).ToArray(),
                    authorizations=b.Policies.Where(p=>p.Polity==actor).ToArray(),
                    foreign_cases=b.Facts["polities"].Where(f=>f.Subject==actor && f.Topic=="cabinet_opportunity_rank" &&
                        f.N("external")==1).ToArray()
                });
            }
            rows.Add(new {month=m,batch=b.Id,parent=b.PreviousBatch,cabinets});
        }
        var result=new {rules=SourceIdentity.Sha256,opening=options.StartYear,options.Seed,
            checkpoint=before.Month,through,reply=reply.Id,starting_status=reply.Status,
            checkpoint_accounts=before.Batches[before.Month].OpeningBalances.Keys.Count,rows,
            terminal=world.StateHash(),conservation=world.Conservation().Numbers};
        using var stream=new FileStream(destination,FileMode.CreateNew,FileAccess.Write);
        JsonSerializer.Serialize(stream,result,Json);
    }
}
