using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace MingMo.Core
{
    internal static class CustodyAudit
    {
        internal static void Read(string save)
        {
            var world=Game.Restore(File.ReadAllText(save));
            var state=world.State;
            int peakTotal=0,peakLocal=0,snapshots=0;
            var cash=new List<object>();
            void Check(IEnumerable<Account> accounts)
            {
                int count=0;
                foreach(var a in accounts)
                {
                    var active=a.Numbers.Where(k=>k.Key.StartsWith("cotton_proceeds/",StringComparison.Ordinal)).ToList();
                    if(active.Sum(k=>k.Value)>a.Silver-a.WorkingCapital||active.Any(k=>k.Value<=0))
                        throw new InvalidDataException("Producer claims exceed ordinary cash: "+a.Id);
                    count+=active.Count;
                    peakLocal=Math.Max(peakLocal,active.Count);
                }
                peakTotal=Math.Max(peakTotal,count);snapshots++;
            }
            foreach(var b in state.Batches.Values)
            {
                Check(b.OpeningBalances.Values);
                if(!b.Facts.TryGetValue("settlement",out var entries))continue;
                foreach(var f in entries.Where(f=>f.Topic=="private_wage_settled"))
                {
                    var sources=f.Numbers.Where(k=>k.Key.StartsWith("funding/",StringComparison.Ordinal))
                        .Select(k=>new {receipt=state.SignalPools[k.Key.Substring(8)],paid=k.Value}).ToList();
                    if(sources.Any(s=>s.receipt.Status!="received"||s.receipt.ReceivedMonth>=b.Month||
                            s.receipt.Recipient!="region:"+f.Subject)||
                        sources.Sum(s=>s.paid)!=f.N("paid_silver"))throw new InvalidDataException("Unconfirmed earnings in payment");
                    cash.Add(new {month=b.Month,region=f.Subject,paid=f.N("paid_silver"),
                        sources=sources.Select(s=>new {s.receipt.Id,s.receipt.SourceMonth,s.receipt.ReceivedMonth,s.paid})});
                }
            }
            Check(state.Accounts.Values);
            Console.WriteLine(JsonSerializer.Serialize(new {rules=SourceIdentity.Sha256,hash=world.StateHash(),month=state.Month,
                opening_and_closing_snapshots=snapshots,max_positive_sources_worldwide=peakTotal,
                max_positive_sources_per_holder=peakLocal,payments=cash}));
        }
    }
}
