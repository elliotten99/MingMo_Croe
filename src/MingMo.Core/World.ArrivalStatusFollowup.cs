using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Decisions;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string ArrivalStatusCopyRequest="arrival_status_receipt_copy_request";
        private const string ArrivalStatusCopyHandover="arrival_status_receipt_copy_handover";

        private static bool IsArrivalStatusCopy(Observation mail) =>
            mail.Topic==ArrivalStatusCopyRequest || mail.Topic==ArrivalStatusCopyHandover ||
            mail.Topic==ArrivalStatusResult && mail.Values.S("copy_request")!="";

        private static int ArrivalStatusDeadline(FlowPool ticket) =>
            checked(ticket.SettledMonth+ArrivalContactMonths);

        private static bool ArrivalStatusCopyAuthority(WorldState cut,FlowPool ticket,Observation original) =>
            cut.Jurisdictions.TryGetValue(ticket.Destination,out var authority) &&
            authority.Controller==original.Values.S("controller") &&
            authority.ControllerSince<=original.SourceMonth;

        private static bool TryOriginalStatusRequest(WorldState cut,FlowPool ticket,string id,out Observation request)
        {
            if(cut.SignalPools.TryGetValue(id,out request) && request.Topic==ArrivalStatusRequest &&
               request.Source==ArrivalAddress(ticket.Id) && request.Recipient=="region:"+ticket.Destination &&
               request.Values.S("ticket")==ticket.Id && request.Values.S("change")!="" &&
               request.Values.N("through_month")==ArrivalStatusDeadline(ticket) &&
               (IsDailyArrivalStatusMail(request)
                ? request.Values.N(DailyStatusSent)>0 && request.Values.N(DailyStatusSent)<=cut.Day &&
                    BusinessMonthForDay(checked((int)request.Values.N(DailyStatusSent)))==request.SourceMonth &&
                    request.Values.N(DailyStatusSent)<ArrivalStatusDeadline(ticket)*30L &&
                    request.Values.S("source_day_commit")==request.BatchId
                : request.SourceMonth+2<=ArrivalStatusDeadline(ticket) &&
                    cut.Batches.TryGetValue(request.SourceMonth,out var origin) && origin.Id==request.BatchId))
                return true;
            request=null;
            return false;
        }

        private static bool SameStatusResult(WorldState cut,FlowPool ticket,Observation request,Observation result)
        {
            if(result.Values.S("request")!=request.Id || result.Values.S("change")!=request.Values.S("change") ||
               result.Values.S("ticket")!=ticket.Id || result.Source!=request.Recipient || result.Recipient!=request.Source ||
               result.Topic!=ArrivalStatusResult || result.SourceMonth>ArrivalStatusDeadline(ticket) ||
               !cut.Batches.TryGetValue(result.SourceMonth,out var performedAt) || performedAt.Id!=result.BatchId ||
               !performedAt.Facts.TryGetValue(ArrivalStatusPerformed,out var performed))return false;
            return performed.Any(f=>f.Basis==result.Values.S("performed") && f.Subject==ticket.Destination &&
                f.S("ticket")==ticket.Id && f.S("change")==request.Values.S("change") && f.Refs.Contains(request.Id) &&
                f.N("day")==performedAt.CutoffExclusive && f.N("office_hours")==1 && f.N("people")==result.Values.N("people"));
        }

    }
}
