using System;
using System.Collections.Generic;

namespace MingMo.Core.People.LocalContact
{
    public enum ParticipantAction { Arrival, GoodsDelivery, Payment, RentPayment, CourtCollection, Loan, Repayment }

    // Result for the original addressee. Quantities belong to its signed monthly
    // statistic (which can cover several flows). A holder may be an institution.
    public sealed class ParticipantNotice
    {
        internal ParticipantNotice() {}
        public string Receipt { get; internal set; }
        public string Flow { get; internal set; }
        public string Observer { get; internal set; }
        public string Source { get; internal set; }
        public string FromHolder { get; internal set; }
        public string ToHolder { get; internal set; }
        public string Obligation { get; internal set; }
        public int SourceMonth { get; internal set; }
        public int ReceivedMonth { get; internal set; }
        public ParticipantAction Action { get; internal set; }
        public long ReportedPeople { get; internal set; }
        public long ReportedGrain { get; internal set; }
        public long ReportedSilver { get; internal set; }
        public long? ReportedOutstanding { get; internal set; }
    }

    // Host's response to one real petition. It does not say who left, arrived,
    // occupied a bed, or agreed as an individual or family.
    public sealed class ReceptionReply
    {
        internal ReceptionReply() {}
        public string Receipt { get; internal set; }
        public IReadOnlyList<string> Invitations { get; internal set; }
        public string Origin { get; internal set; }
        public string Host { get; internal set; }
        public long Requested { get; internal set; }
        public long Offered { get; internal set; }
        public long Declined { get; internal set; }
    }

    // A sparse candidate for World when a current transaction requires continuity
    // of this actual traveller. The stable anchor is the native journey ID.
    public sealed class SingleArrivalSource
    {
        internal SingleArrivalSource() {}
        public string Flow { get; internal set; }
        public string Origin { get; internal set; }
        public string Region { get; internal set; }
        public int CommittedDay { get; internal set; }
        public string ReportedGroup { get; internal set; }
    }

    public static class NativeParticipantEvidence
    {
        // Consult once for a selected native flow on the arrival cutoff. World
        // owns the separate demand, single-use, version and available-subset gates.
        public static SingleArrivalSource SingleArrival(WorldState closed,string flowId)
        {
            if(closed==null || string.IsNullOrEmpty(flowId) || closed.Month<=0 ||
               (long)closed.Month*30!=closed.Day || !closed.FlowPools.TryGetValue(flowId,out var p) ||
               p.Id!=flowId || p.People!=1 || p.SettledMonth!=closed.Month ||
               ContactWorldEvidence.MigrationArrival(p,closed.Day)==null ||
               !closed.Batches.TryGetValue(p.StartMonth,out var departure) || p.BatchId!=departure.Id ||
               !departure.PostedFlows.Contains(flowId) || !closed.Batches.TryGetValue(closed.Month,out var arrival) ||
               !arrival.SettledFlows.Contains(flowId))return null;
            string reportedGroup=null;
            foreach(var group in p.PeopleGroups)
            {
                if(group.Value==0)continue;
                if(group.Value!=1 || reportedGroup!=null || string.IsNullOrEmpty(group.Key))return null;
                reportedGroup=group.Key;
            }
            if(p.PeopleGroups.Count>0 && reportedGroup==null)return null;
            return new SingleArrivalSource { Flow=p.Id,Origin=p.Origin,Region=p.Destination,
                CommittedDay=closed.Day,ReportedGroup=reportedGroup };
        }

        // Pass the world already committed at P1. Do not pass the current day's
        // uncommitted draft. The host decides when the resulting input is read.
        private static Observation Delivered(WorldState state,string observer,string id)
        {
            if(state==null || string.IsNullOrEmpty(id) || string.IsNullOrEmpty(observer) ||
               !state.SignalPools.TryGetValue(id,out var n) || n.Id!=id ||
               ContactWorldEvidence.Received(n,observer,state.Day)==null || n.ReceivedMonth>state.Month)
                return null;
            return n;
        }

        // Original native archive only. Receipt references to upstream goods or
        // other contracts cannot stand in for the flow that actually settled.
        public static ParticipantNotice Read(WorldState state,string flowId,string observer,string noticeId)
        {
            var n=Delivered(state,observer,noticeId);
            if(n==null || string.IsNullOrEmpty(flowId) || !n.Values.Refs.Contains(flowId) ||
               !state.FlowPools.TryGetValue(flowId,out var p) || p.Id!=flowId || p.Status!="settled" ||
               p.SettledMonth!=n.SourceMonth || !state.Accounts.TryGetValue(p.Origin,out var from) ||
               !state.Accounts.TryGetValue(p.Destination,out var to))return null;

            var v=n.Values;
            string obligation="";
            long? outstanding=null;
            ParticipantAction action;
            switch(n.Topic)
            {
                case "migration_arrived":
                    if(p.Kind!="migration" || p.People<=0 || v.N("people")<p.People)return null;
                    action=ParticipantAction.Arrival;break;
                case "trade_received": case "merchant_goods_received": case "fiber_received":
                    if(p.Kind!="trade" && p.Kind!="fiber_trade")return null;
                    action=ParticipantAction.GoodsDelivery;break;
                case "trade_paid": case "merchant_payment_received": case "fiber_paid":
                    if(p.Kind!="payment" || p.Silver<=0)return null;
                    action=ParticipantAction.Payment;break;
                case "rent_settled":
                    obligation=v.S("obligation_id");
                    if(p.Kind!="rent" || obligation!=p.Basis || !state.RentClaims.TryGetValue(obligation,out var rent) ||
                       rent.Payer!=p.Origin || rent.Payee!=p.Destination || v.S("payer")!=rent.Payer ||
                       v.S("payee")!=rent.Payee || observer!="region:"+rent.Region || n.Source!=observer)return null;
                    action=ParticipantAction.RentPayment;break;
                case "loan_settled": case "repayment_settled": case "court_collection_settled":
                    obligation=v.S("claim");
                    if(n.Topic!=p.Kind+"_settled" || obligation!=p.Basis ||
                       !state.Credits.TryGetValue(obligation,out var debt) || v.S("creditor")!=debt.Lender ||
                       v.S("debtor")!=debt.Borrower || (p.Kind=="loan"?debt.Lender:debt.Borrower)!=p.Origin ||
                       (p.Kind=="loan"?debt.Borrower:debt.Lender)!=p.Destination ||
                       n.Source!="region:"+to.Location ||
                       (observer!="region:"+to.Location && observer!="region:"+from.Location))return null;
                    if(p.Kind=="court_collection" && (p.Authorization.Length==0 || p.Authorization!=v.S("authorization")))return null;
                    if(v.N("principal")<v.N("cumulative_repaid") || v.N("cumulative_repaid")<0)return null;
                    outstanding=v.N("principal")-v.N("cumulative_repaid");
                    action=p.Kind=="loan"?ParticipantAction.Loan:
                        p.Kind=="repayment"?ParticipantAction.Repayment:ParticipantAction.CourtCollection;
                    break;
                default:return null;
            }
            if(obligation.Length==0)
            {
                bool payment=action==ParticipantAction.Payment;
                if(v.S("origin")!=(payment?p.Destination:p.Origin) || v.S("destination")!=(payment?p.Origin:p.Destination) ||
                   n.Source!="region:"+from.Location || observer!="region:"+to.Location)return null;
            }
            return new ParticipantNotice {Action=action,Receipt=n.Id,Flow=flowId,Observer=observer,Source=n.Source,
                FromHolder=p.Origin,ToHolder=p.Destination,Obligation=obligation,ReportedOutstanding=outstanding,
                SourceMonth=n.SourceMonth,ReceivedMonth=n.ReceivedMonth,ReportedGrain=v.N("grain"),
                ReportedPeople=v.N("people"),ReportedSilver=v.N("silver")};
        }

        public static ReceptionReply ReadReception(WorldState state,string observer,string noticeId)
        {
            var n=Delivered(state,observer,noticeId);
            if(n==null || n.Topic!="migration_host_response")return null;
            var v=n.Values;
            string host=v.S("destination"),source=v.S("origin");
            long requested=v.N("requested"),offered=v.N("offered");
            if(source.Length==0 || host.Length==0 || source==host || n.Source!="region:"+host ||
               observer!="region:"+source || v.N("as_of")!=n.SourceMonth || requested<=0 || offered<0 ||
               offered>requested || v.N("declined")!=requested-offered)return null;
            var invitations=new List<string>();
            foreach(var id in v.Refs)
            {
                var invitation=Delivered(state,observer,id);
                if(invitation==null || invitation.Topic!="regional_offer" || invitation.Source!=n.Source ||
                   invitation.ReceivedMonth>=n.SourceMonth)return null;
                if(!invitations.Contains(id))invitations.Add(id);
            }
            if(invitations.Count==0)return null;
            return new ReceptionReply {Receipt=n.Id,Origin=source,Host=host,Invitations=invitations.AsReadOnly(),
                Requested=requested,Offered=offered,Declined=requested-offered};
        }
    }
}
