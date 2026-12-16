using System;
using System.Linq;
using System.Collections.Generic;
using MingMo.Core.People.Nature;

namespace MingMo.Core.People.LocalContact
{
    // One committed ticket, never another balance or a beneficiary assignment.
    // Missing evidence means unknown; callers must not drop the dependency.
    public sealed class TransferContact
    {
        public string Flow { get; }
        public string Origin { get; }
        public string Destination { get; }
        public string Basis { get; }
        public string Authorization { get; }
        public bool Settled { get; }
        public ResidentProjection Transit { get; }
        public ArrivedResidentGroup Arrival { get; }
        public bool Outstanding { get; }

        private TransferContact(FlowPool flow, bool outstanding)
        {
            Flow=flow.Id; Origin=flow.Origin; Destination=flow.Destination;
            Basis=flow.Basis; Authorization=flow.Authorization;
            Settled=flow.Status=="settled"; Outstanding=outstanding;
            if(flow.Kind=="migration")
            {
                if(Settled)Arrival=PeopleNatureGroups.FromArrival(flow);
                else Transit=PeopleNatureGroups.FromTransit(flow);
            }
        }

        // Account settlement only. Neither a person in the destination region
        // nor a successor group inherits the right to receive or spend.
        public bool ReceivedByAccount(string account) =>
            Settled && Arrival==null && account==Destination;

        public static TransferContact Read(WorldState closed,string flowId)
        {
            if(closed==null || string.IsNullOrWhiteSpace(flowId) ||
               !closed.FlowPools.TryGetValue(flowId,out var f) || f.Id!=flowId ||
               string.IsNullOrWhiteSpace(f.BatchId) || f.StartMonth<1 || f.StartMonth>closed.Month ||
               f.DueMonth<f.StartMonth || f.Origin==f.Destination ||
               !closed.Accounts.ContainsKey(f.Origin) || !closed.Accounts.ContainsKey(f.Destination) ||
               !closed.Batches.TryGetValue(f.StartMonth,out var sent) || sent.Id!=f.BatchId ||
               sent.Month!=f.StartMonth || sent.CutoffExclusive<=0 || sent.CutoffExclusive>closed.Day ||
               sent.PostedFlows.Count(id=>id==flowId)!=1)return null;
            long daily=World.ArchivedContractDeparture(closed,f,sent);
            if(f.DueMonth==f.StartMonth && daily==0)return null;
            bool pending=f.Status=="in_transit";
            if(pending)
            {
                if(f.SettledMonth!=0)return null;
            }
            else if(f.Status!="settled" || f.SettledMonth<f.DueMonth || f.SettledMonth>closed.Month ||
                !closed.Batches.TryGetValue(f.SettledMonth,out var arrived) || arrived.Month!=f.SettledMonth ||
                arrived.CutoffExclusive<sent.CutoffExclusive || arrived.CutoffExclusive>closed.Day ||
                arrived.CutoffExclusive==sent.CutoffExclusive && (daily==0 || f.SettledMonth!=f.StartMonth) ||
                arrived.SettledFlows.Count(id=>id==flowId)!=1)return null;

            if(f.Kind=="migration")
            {
                if(f.Route.Count==0 || f.People<=0)return null;
                return new TransferContact(f,pending);
            }
            if(f.Silver<=0 || string.IsNullOrWhiteSpace(f.Basis))return null;
            if(f.Kind=="rent")
            {
                if(!closed.RentClaims.TryGetValue(f.Basis,out var rent) || rent.Id!=f.Basis ||
                   rent.Payer!=f.Origin || rent.Payee!=f.Destination ||
                   !AccountsFor(rent.Assessed,rent.Paid,rent.InPayment,f.Silver,pending))return null;
                return new TransferContact(f,rent.Assessed!=rent.Paid);
            }
            if(f.Kind!="repayment" && f.Kind!="court_collection" && f.Kind!="loan")return null;
            if(!closed.Credits.TryGetValue(f.Basis,out var debt) || debt.Id!=f.Basis ||
               debt.Repaid<0 || debt.Principal<debt.Repaid || debt.InRepayment<0 ||
               debt.InRepayment>debt.Principal-debt.Repaid)return null;
            if(f.Kind=="loan")
            {
                if(debt.Lender!=f.Origin || debt.Borrower!=f.Destination ||
                   (!pending && (debt.Principal<f.Silver || debt.OpenedMonth<=0 || debt.OpenedMonth>f.SettledMonth)))return null;
            }
            else if(debt.Borrower!=f.Origin || debt.Lender!=f.Destination ||
               debt.OpenedMonth<=0 || debt.OpenedMonth>f.StartMonth ||
               (f.Kind=="court_collection" && (string.IsNullOrWhiteSpace(f.Authorization) ||
                    !closed.SignalPools.TryGetValue(f.Authorization,out var award) || award.Id!=f.Authorization ||
                    award.Topic!="justice_award" || award.Values.S("claim")!=debt.Id || award.Status!="received" ||
                    award.Source!="region:"+f.Origin || award.Recipient!=award.Source ||
                    award.ReceivedMonth<1 || (daily==0 ? award.ReceivedMonth>=f.StartMonth :
                        award.Values.N("post_readable_day")<1 || award.Values.N("post_readable_day")>daily) ||
                    !closed.AwardDebits.TryGetValue(f.Authorization,out var debited) ||
                    debited<f.Silver || debited>award.Values.N("limit"))) ||
               !AccountsFor(debt.Principal,debt.Repaid,debt.InRepayment,f.Silver,pending))return null;
            return new TransferContact(f,pending || debt.Repaid!=debt.Principal);
        }

        private static bool AccountsFor(long due,long paid,long travelling,long amount,bool pending) =>
            paid>=0 && paid<=due && travelling>=0 && travelling<=due-paid &&
            amount<=(pending?travelling:paid);

        // A conservative veto on an otherwise eligible contact merge. World
        // supplies the complete set of links BEFORE relabelling, scoped to
        // the original subject; no tag match is proof of a successor.
        public static bool CanRequestMergeAudit(WorldState closed,ContactScope subject,
            IEnumerable<ContactEvidence> evidence, IEnumerable<string> originalFlows)
        {
            if(closed==null || subject==null || subject.Day!=closed.Day || !subject.MergeDependenciesChecked ||
               originalFlows==null || evidence==null || !LocalContactRules.Evaluate(subject,evidence).MayRequestMergeAudit)return false;
            foreach(string id in originalFlows)
                if(Read(closed,id)?.Outstanding!=false)return false;
            return true;
        }
    }
}
