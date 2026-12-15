using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Nature;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string ArrivalOfficeBookingTopic = "arrival_status_review_booked";
        private const string ArrivalOfficeDispositionTopic = "arrival_status_review_booking_disposition";

        private static string ArrivalOfficeBookingKey(OfficeReviewBooking booking) =>
            Key(ArrivalOfficeBookingTopic,booking.Request.Ticket,booking.Request.Change);

        private static IEnumerable<OfficeReviewBooking> ReadArrivalOfficeBookings(WorldState closed)
        {
            // The original case remains unique across its finite contact window.
            for(int month=Math.Max(1,closed.Month-ArrivalContactMonths);month<=closed.Month;month++)
            {
                if(!closed.Batches[month].Facts.TryGetValue(ArrivalOfficeBookingTopic,out var rows))continue;
                foreach(var row in rows)
                {
                    var request=new OfficeReviewBookingRequest(row.S("ticket"),row.Subject,row.S("change"),
                        row.S("verification"),row.S("request"),checked((int)row.N("received_month")),
                        checked((int)row.N("through_month")));
                    var booking=new OfficeReviewBooking(request,month);
                    if(row.Basis!=ArrivalOfficeBookingKey(booking) || row.N("due_month")!=booking.DueMonth ||
                       row.N("held_hours")!=1)
                        throw new InvalidOperationException("Invalid committed arrival office booking.");
                    yield return booking;
                }
            }
        }

        private static bool HasArrivalOfficeDisposition(WorldState closed,string ticket,string change)
        {
            string key=Key(ArrivalOfficeDispositionTopic,ticket,change);
            for(int month=Math.Max(1,closed.Month-ArrivalContactMonths);month<=closed.Month;month++)
                if(closed.Batches[month].Facts.TryGetValue(ArrivalOfficeDispositionTopic,out var rows) &&
                   rows.Any(row=>row.Basis==key))return true;
            return false;
        }

        private static Fact ArrivalOfficeDisposition(OfficeReviewBooking booking,int month,string status,string reason)
        {
            var row=new Fact{Topic=ArrivalOfficeDispositionTopic,Subject=booking.Request.Region,
                Basis=Key(ArrivalOfficeDispositionTopic,booking.Request.Ticket,booking.Request.Change)};
            row.Text["ticket"]=booking.Request.Ticket;
            row.Text["change"]=booking.Request.Change;
            row.Text["status"]=status;
            if(reason.Length>0)row.Text["reason"]=reason;
            row.Numbers["day"]=checked(month*30);
            row.Numbers["office_hours"]=status=="performed"?1:0;
            row.Refs.Add(ArrivalOfficeBookingKey(booking));
            return row;
        }

        private const string DayOfficeQueuePrefix="arrival-office-day-queue/";

        private static string DayOfficeQueueBasis(Observation request) =>
            Key("arrival-office-day-queue",request.Values.S("ticket"),request.Values.S("change"));

        private sealed class DayOfficeQueueEntry
        {
            internal string Basis;
            internal Record Record;
            internal Observation Request;
        }

        private static bool IsDayOfficeQueueRecord(string key) =>
            key.StartsWith(DayOfficeQueuePrefix,StringComparison.Ordinal);

        private static void ClearDayOfficeQueueRows(DomainState publicOffice)
        {
            foreach(var key in publicOffice.Rows.Keys.Where(IsDayOfficeQueueRecord).ToArray())
                publicOffice.Rows.Remove(key);
        }

        private static IEnumerable<DayOfficeQueueEntry> ReadDailyArrivalOfficeQueue(WorldState closed,int month)
        {
            foreach(var pair in closed.Domains["public"].Rows.Where(row=>IsDayOfficeQueueRecord(row.Key)))
            {
                var row=pair.Value;
                if(row.N("month")!=month)continue;
                if(!closed.SignalPools.TryGetValue(row.S("request"),out var request) ||
                   !IsDailyArrivalStatusMail(request) || request.Topic!=ArrivalStatusRequest ||
                   !ArrivalStatusDelivered(closed,request) || request.Values.S("region")!=row.S("region") ||
                   request.Recipient!="region:"+row.S("region") || request.Values.S("ticket")!=row.S("ticket") ||
                   request.Values.S("change")!=row.S("change") || pair.Key!=DayOfficeQueueBasis(request))
                    throw new InvalidOperationException("Invalid committed daily office queue source.");
                long day=row.N("day");
                if(day<=request.Values.N(DailyStatusReached) || day>closed.Day ||
                   BusinessMonthForDay(checked((int)day))!=month)
                    throw new InvalidOperationException("Invalid committed daily office queue date.");
                yield return new DayOfficeQueueEntry{Basis=pair.Key,Record=row,Request=request};
            }
        }

        private void StageDailyArrivalOfficeQueue(int day,WorldState authority,DailyArrivalUpdates updates)
        {
            // A queue record is the office's own ordered intake, not a change
            // to the received letter or a debit of future staff hours.
            if(day%30==0 || state.Month==0)return;
            int month=BusinessMonthForDay(day);
            var ready=ReadArrivalStatusQueue(state,authority,month).Where(row=>IsDailyArrivalStatusMail(row.Request)).ToArray();
            if(ready.Length==0)return;
            var prior=state.Batches[state.Month];
            var formerBookings=ReadArrivalOfficeBookings(state).Where(b=>b.DueMonth==month).ToArray();
            var occupied=ReadDailyArrivalOfficeQueue(state,month).ToLookup(row=>row.Record.S("region"),StringComparer.Ordinal);
            var oldRows=state.Domains["public"].Rows;
            foreach(var region in ready.GroupBy(c=>c.Ticket.Destination,StringComparer.Ordinal))
            {
                string rid=region.Key;
                if(!prior.Regions.TryGetValue(rid,out var staff))continue;
                long ceiling=OfficeCapacity(state,rid,staff.QualifiedServiceWorkers);
                prior.OfficeHoursUsed.TryGetValue(rid,out var publicUsed);
                prior.EconomyOfficeHoursUsed.TryGetValue(rid,out var marketUsed);
                long free=Math.Max(0,ceiling-publicUsed-marketUsed-occupied[rid].Count()-
                    formerBookings.Count(b=>b.Request.Region==rid));
                if(free==0)continue;
                foreach(var c in region.Where(row=>!oldRows.ContainsKey(DayOfficeQueueBasis(row.Request)) &&
                            !formerBookings.Any(b=>b.Request.Request==row.Request.Id))
                        .OrderBy(row=>row.Request.Values.N(DailyStatusReached))
                        .ThenBy(row=>row.Request.Id,StringComparer.Ordinal).Take(checked((int)Math.Min(free,int.MaxValue))))
                {
                    var row=new Record{Text={["request"]=c.Request.Id,["ticket"]=c.Ticket.Id,["region"]=rid,
                            ["change"]=c.Request.Values.S("change"),["prior_cut"]=prior.Id},
                        Numbers={["day"]=day,["month"]=month,["prior_limit"]=ceiling}};
                    (updates.OfficeQueue??=new SortedDictionary<string,Record>(StringComparer.Ordinal))
                        .Add(DayOfficeQueueBasis(c.Request),row);
                }
            }
        }

        private static Fact DailyOfficeQueueDisposition(DayOfficeQueueEntry claim,int month,bool performed,string cause)
        {
            var row=new Fact{Topic=ArrivalOfficeDispositionTopic,Subject=claim.Record.S("region"),
                Basis=Key(ArrivalOfficeDispositionTopic,claim.Record.S("ticket"),claim.Record.S("change"))};
            row.Text["ticket"]=claim.Record.S("ticket");
            row.Text["change"]=claim.Record.S("change");
            row.Text["queue_kind"]="day_docket_slot";
            row.Text["status"]=performed?"performed":"released";
            if(!performed)row.Text["reason"]=cause;
            row.Numbers["day"]=checked(month*30);
            row.Numbers["queue_day"]=claim.Record.N("day");
            row.Numbers["office_hours"]=performed?1:0;
            row.Refs.AddRange(new[]{claim.Request.Id,claim.Basis});
            return row;
        }

        private void ReserveArrivalOffice(WorldState draft,Batch batch)
        {
            if(UsesEmployment)CloseArrivalDockets(draft,batch);
            // At closing, a delivered request can claim a place on the next
            // docket. Capacity must be rechecked when that docket is executed.
            var ready=ReadArrivalStatusQueue(draft,draft,checked(batch.Month+1));
            if(ready.Count==0)return;
            var existing=ReadArrivalOfficeBookings(draft).ToArray();
            var rows=new List<Fact>();
            foreach(var region in ready.GroupBy(c=>c.Ticket.Destination,StringComparer.Ordinal)
                        .OrderBy(g=>g.Key,StringComparer.Ordinal))
            {
                string rid=region.Key;
                var requests=region.Select(c=>new OfficeReviewBookingRequest(c.Ticket.Id,rid,
                    c.Offer.Values.S("change"),c.Verified.Basis,c.Request.Id,c.Request.ReceivedMonth,
                    checked((int)c.Offer.Values.N("through_month"))));
                batch.OfficeHoursUsed.TryGetValue(rid,out var publicUsed);
                batch.EconomyOfficeHoursUsed.TryGetValue(rid,out var marketUsed);
                long ceiling=OfficeCapacity(draft,rid,draft.Accounts[rid].QualifiedServiceWorkers);
                foreach(var booking in ResidentArrivalOfficeBooking.Reserve(rid,batch.Month,ceiling,publicUsed,
                            marketUsed,requests,existing))
                {
                    var request=booking.Request;
                    var row=new Fact{Topic=ArrivalOfficeBookingTopic,Subject=rid,Basis=ArrivalOfficeBookingKey(booking)};
                    row.Text["ticket"]=request.Ticket;
                    row.Text["change"]=request.Change;
                    row.Text["verification"]=request.Verification;
                    row.Text["request"]=request.Request;
                    row.Numbers["received_month"]=request.ReceivedMonth;
                    row.Numbers["through_month"]=request.ThroughMonth;
                    row.Numbers["due_month"]=booking.DueMonth;
                    row.Numbers["held_hours"]=1;
                    row.Numbers["staffing_at_booking"]=ceiling;
                    row.Numbers["public_used_at_booking"]=publicUsed;
                    row.Numbers["market_used_at_booking"]=marketUsed;
                    row.Refs.AddRange(new[]{request.Request,request.Verification,batch.Id});
                    rows.Add(row);
                }
            }
            if(rows.Count>0)batch.Facts.Add(ArrivalOfficeBookingTopic,rows);
        }
    }
}
