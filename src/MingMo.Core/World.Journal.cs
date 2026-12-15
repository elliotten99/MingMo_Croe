using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        /// <summary>Advance on the ordinary world clock. Return a detached audit
        /// entry for each newly closed day. An incomplete day has no entry.
        /// No observer code runs inside the commit, and no history is attached
        /// to a save. A caller can collect bounded windows for a long run.</summary>
        public IReadOnlyList<Record> AdvanceWithReceipts(long target)
        {
            var journal=new List<Record>();
            MoveToSecond(target,journal);
            return journal;
        }

        private Record JournalEntry(Change[] windows)
        {
            var frame=state.Domains[DayFrame];
            var clock=frame.Rows["clock"];
            var row=Conservation();
            row.Numbers["day"]=Day;
            row.Numbers["at"]=ElapsedSeconds;
            row.Numbers["period"]=state.Month;
            row.Numbers["received"]=state.Known.Count;
            row.Numbers["letters"]=state.SignalPools.Count;
            row.Numbers["local_reviews"]=clock.N("local_reviews");
            row.Numbers["general_reviews"]=clock.N("general_reviews");
            row.Text["day_chain"]=clock.S("chain");
            row.Text["p1"]=dayProgress.LastP1.ResultToken;
            row.Text["p2"]=dayProgress.LastP2.ResultToken;
            // Include custody and rights outside the regional accounts.
            // Closed historical batches are immutable. Hash each exactly
            // once at its own boundary. The terminal StateHash in a replay
            // additionally covers every archived message and older batch.
            var active=state.FlowPools.Values.Where(x=>x.Status=="in_transit").ToList();
            row.Numbers["in_transit"]=active.Count;
            row.Text["operating"]=WorldSave.Digest(state.Accounts,active,state.Assets,state.AssetProjects,
                state.Jurisdictions,state.Credits,state.RentClaims,state.ServiceAccounts,state.Policies,state.Modifiers,
                state.CapacityBonus,state.AdminBonus,state.AssetFundingUsed,state.AssetExposures,
                state.FiberOfferSold,state.AwardSettled,state.AwardDebits);
            foreach(string id in opening.Regions.Keys)
                row.Text["region/"+id]=WorldSave.Digest(state.Accounts[id],state.Jurisdictions[id],frame.Rows["local/"+id]);
            if(Day%30==0)row.Text["batch"]=WorldSave.Digest(state.Batches[state.Month]);
            // Actual invocation order of posting windows. A window may
            // legally post zero goods, so do not count it as a transaction.
            foreach(var item in windows)
                row.Refs.Add(item.At.ToString("D5",CultureInfo.InvariantCulture)+"/"+item.Key);
            row.Refs.Add("86400/close");
            return row;
        }
    }
}
