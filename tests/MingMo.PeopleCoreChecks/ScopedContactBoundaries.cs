using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MingMo.Core;
using MingMo.Core.People.Decisions;

internal static class ScopedContactBoundaries
{
    internal static void Run()
    {
        var options=new WorldOptions { StartYear=1640,Seed=0 };
        var standard=Game.Open(options);
        standard.AdvanceTo(45);
        if(standard.State.SignalPools.Values.Any(a=>a.Topic==BilateralContact.RequestTopic || a.Topic==BilateralContact.ReplyTopic))
            throw new InvalidOperationException("A default World created bilateral correspondence without a configured case.");
        const string anonymous="group:register-case/nanjing/missing/appointment/surveyors";
        const string official="group:register-case/nanjing/missing/appointment/registrar";
        RejectPublication(options,"public","region:nanjing","region:nanjing",BilateralContact.RequestTopic);
        RejectPublication(options,"public",anonymous,official,BilateralContact.RequestTopic);
        RejectPublication(options,"public","region:nanjing",official,"other_domain_signal");
        RejectPublication(options,"economy",anonymous,official,BilateralContact.ReplyTopic);
        RejectAddress(()=>standard.View(anonymous));
        RejectAddress(()=>standard.Recall("person:private-registrar",standard.State.Month,BilateralContact.ReplyTopic));
        Console.WriteLine("Default World emits no case mail; ordinary, private, unauthorized, and fabricated endpoints cannot bypass routing.");
    }

    private static void RejectPublication(WorldOptions options,string domain,string source,string recipient,string topic)
    {
        var actual=(IEnumerable<DomainRule>)typeof(Game).GetMethod("Rules",BindingFlags.Static|BindingFlags.NonPublic)!
            .Invoke(null,null)!;
        var rules=actual.Select(rule=>rule.Id!=domain?rule:
            new DomainRule(rule.Id,rule.Version,rule.Initial,input=>
            {
                var plan=rule.Plan(input);
                if(input.Month==1)plan.Signals.Add(new Signal { Sender=source,Recipient=recipient,Topic=topic,
                    Values=new Record { Text={ ["business_key"]="invented-case",["reference_id"]="invented-intent",
                        ["observation_key"]="invented-case" } } });
                return plan;
            }) { ImplementationId="qa-scope-negative/1" }).ToArray();
        var world=new World(Geography.Create(options),options,rules);
        world.AdvanceTo(29);
        string before=world.Save();
        try { world.AdvanceTo(30); }
        catch(InvalidOperationException e) when(e.Message.Contains("scoped parties",StringComparison.Ordinal))
        {
            if(world.Save()==before)return;
            throw new InvalidOperationException("Invalid role mail changed the World despite rejected settlement.");
        }
        throw new InvalidOperationException("Unqualified role mail was accepted.");
    }

    private static void RejectAddress(Action read)
    {
        try { read(); }
        catch(ArgumentException) { return; }
        throw new InvalidOperationException("An unregistered case or personal address was recognized.");
    }
}
