using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // One dispute over one working-capital facility. Dates are inclusive
        // operating days. An order cannot recall a payment already in transit.
        private const string WorkingHold = "v5/working_credit_hold";
        private readonly Record workingHold;
        private readonly string heldClaim;

        private static string CheckWorkingHold(Record r,Opening opening)
        {
            if(r==null || r.Numbers.Count!=3 || r.Text.Count!=2 || r.Refs.Count!=0 ||
                r.N("issue_month")<1 || r.N("issue_month")>int.MaxValue/30 ||
                r.N("from_day")<1 || r.N("through_day")<r.N("from_day") || r.N("through_day")>=int.MaxValue ||
                !opening.Regions.ContainsKey(r.S("borrower")) || r.S("lender")==r.S("borrower") ||
                !(opening.Regions.ContainsKey(r.S("lender")) ||
                  opening.PrivateHolders.TryGetValue(r.S("lender"),out var local) &&
                  local.Region==r.S("borrower") && (local.Role=="land_title" || local.Role=="land_heir")))
                throw new ArgumentException("Invalid working credit hold");
            return "credit/"+Number(r.N("issue_month"))+"/"+r.S("lender")+"/"+r.S("borrower");
        }

        private bool HoldActive(int day) =>
            workingHold!=null && day>=workingHold.N("from_day") && day<=workingHold.N("through_day");

        private bool WorkingHeld(CreditAccount c,int day) =>
            c.Purpose=="working_capital" && c.Id==heldClaim && HoldActive(day);

        // A validated offer is still subject to the World clearing desk.
        private bool RefuseHeldAdvance(WorldState draft,Batch batch,FlowProposal p)
        {
            if(p.Kind!="loan" || p.Purpose!="working_capital" || !HoldActive(batch.CutoffExclusive))
                return false;
            // A retry may have a new issue month but cannot use the same
            // signed application while the original refusal remains in force.
            var request=draft.Domains["economy"].Rows["credit/offer/"+p.Basis].Refs[0];
            if(p.Basis!=heldClaim &&
                !(draft.Batches.TryGetValue((int)workingHold.N("issue_month"),out var original) &&
                  original.Facts.TryGetValue("settlement",out var entries) &&
                  entries.Any(f=>f.Topic=="working_advance_held" && f.Basis==heldClaim && f.Refs.Contains(request))))
                return false;
            Journal(batch,new Fact { Topic="working_advance_held", Subject=p.Destination, Basis=p.Basis,
                Text={["lender"]=p.Origin}, Numbers={["day"]=batch.CutoffExclusive,["proposed"]=p.Silver},
                Refs={request} });
            return true;
        }

        // Apply to detached planner and clearing views only. Removing both
        // leaves ordinary free silver unchanged. The loan, cash, and matching
        // encumbrance stay on the actual books; no parallel escrow is minted.
        private void ExcludeHeldWorking(WorldState draft,SortedDictionary<string,Account> view,int day)
        {
            if(!HoldActive(day) || !draft.Credits.TryGetValue(heldClaim,out var c) ||
                c.WorkingBalance==0) return;
            var payer=view[c.Borrower];
            payer.WorkingCapital-=c.WorkingBalance;
            payer.Silver-=c.WorkingBalance;
            if(payer.WorkingCapital<0 || payer.Silver<0)
                throw new InvalidOperationException("Held principal missing from cash view");
        }

        // No backdating: spent funds and an already released balance remain
        // untouched. A freeze after maturity stays only fresh collections.
        private void ReportWorkingHold(Record row,CreditAccount c,int day)
        {
            if(workingHold==null || c.Id!=heldClaim || c.Purpose!="working_capital" || row.N("paid_day")>0)return;
            if(WorkingHeld(c,day))
            {
                if(row.N("hold_started")==0)row.Numbers["hold_started"]=day;
                row.Numbers["held_working"]=c.WorkingBalance;
                if(row.N("still_due")>0)row.Text["state"]="credit_hold";
            }
            else if(row.N("hold_started")>0 && row.N("hold_ended")==0)
            {
                if(row.S("state")=="credit_hold")
                    row.Text["state"]=day<=row.N("due_day")?"active":"due";
                row.Numbers["hold_ended"]=day;
                row.Numbers["held_working"]=0;
            }
        }
    }
}
