using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // The district facilitating an introduction knows its own register
        // and two delivered reports. It cannot inspect either distant account.
        public const string MarketIntroductions="v5/market/introductions";
        private const string Introductions="introduction/", Introduced="market_introduction";
        private static bool Introduction(Record row) => row.S("purpose")==Introduced;
        private static bool IndirectGrain(Record row) => ReliefOrder(row)||Introduction(row);

        private bool UsesIntroductions
        {
            get
            {
                if (!options.Parameters.TryGetValue(MarketIntroductions,out var p)) return false;
                if (p==null || p.Numbers.Count!=1 || p.Text.Count!=0 || p.Refs.Count!=0 ||
                    p.N("enabled",-1)<0 || p.N("enabled")>1)
                    throw new ArgumentException("Invalid market introduction switch");
                return p.N("enabled")==1 && DailyGrainMarket;
            }
        }

        private bool CanIntroduce(WorldState w,string broker,int day)
        {
            var j=w.Jurisdictions[broker];
            if (!w.Domains["polities"].Rows.TryGetValue("cabinet/"+j.Controller,out var cabinet) ||
                cabinet.N("active")==0) return false;
            if (opening.Metadata.S("market_registration_model")!="regional_register/1") return true;
            return w.Domains["economy"].Rows.TryGetValue("market_register/"+broker,out var license) &&
                license.N("valid_until")>=BusinessMonthForDay(day) && license.S("controller")==j.Controller &&
                license.S("collector")==j.Collector;
        }

        private bool HeardOffer(Observation note,string broker,int day)
        {
            var v=note.Values;
            string region=v.S("region");
            return note.Topic=="regional_offer" && note.Status=="received" && IsPost(note) &&
                note.Source=="region:"+region && note.Recipient=="region:"+broker && region!=broker &&
                v.N("post_readable_day")>0 && v.N("post_readable_day")<=day &&
                v.N("post_sent_day")+90>=day && PostCurrent(note,day) &&
                opening.Routes.TryGetValue(v.S("post_edge/0"),out var edge) &&
                edge.Origin==region && edge.Destination==broker && GrainContact(edge)!=null;
        }

        // A current report of both scarcity and means, and an independent
        // report of saleable grain. An introduction is not a bid, a quote
        // transferable to a third party, or evidence of current stock.
        private void PlanIntroductions(int day,WorldState closed,DomainState plan)
        {
            if (!UsesIntroductions || closed.Month==0) return;
            var prior=closed.Domains[DayFrame];
            var reports=closed.Known.Values.Where(n=>n.Topic=="regional_offer").ToLookup(n=>n.Recipient,StringComparer.Ordinal);
            foreach (string broker in opening.Regions.Keys)
            {
                string key=Introductions+broker;
                prior.Rows.TryGetValue(key,out var old);
                if (old!=null && !plan.Rows.ContainsKey(key)) plan.Rows.Add(key,old);
                if (!prior.Rows.TryGetValue("review/"+broker,out var review) ||
                    review.N("starts")>day || review.N("through")<day || old!=null &&
                    (old.N("cut")==review.N("decided") || old.S("status")=="ready")) continue;
                var desk=plan.Rows[LevyDesk+broker];
                if (OfficeShift.Remaining(desk)<1 || !CanIntroduce(closed,broker,day)) continue;
                var visible=reports["region:"+broker].Where(o=>HeardOffer(o,broker,day)).ToList();
                var choices=from request in visible
                            where GrainMarket.Emergency(request.Values)
                            let buyer=request.Values.S("region")
                            from offer in visible
                            let seller=offer.Values.S("region")
                            where offer.Values.N("grain")>0 && offer.Values.N("unit_price")>0 &&
                                seller!=buyer && !opening.Regions[buyer].MarketContacts.Contains(seller) &&
                                (old==null || old.Refs[0]!=request.Id || old.Refs[1]!=offer.Id)
                            let potential=Math.Min(request.Values.N("food_need"),
                                Math.Min(offer.Values.N("grain"),request.Values.N("buying_budget")/offer.Values.N("unit_price")))
                            where potential>0
                            let pick=opening.Routes[offer.Values.S("post_edge/0")]
                            let last=GrainReturn(opening.Routes[request.Values.S("post_edge/0")])
                            orderby potential descending, pick.TravelDays+last.TravelDays
                            select new {request,offer,seller,buyer,pick,last};
                var pair=choices.FirstOrDefault();
                if (pair==null || !OfficeShift.Reserve(desk,"introduction")) continue;
                var prepared=new Record();
                prepared.Text["via"]=broker;
                prepared.Text["seller"]=pair.seller;
                prepared.Text["buyer"]=pair.buyer;
                prepared.Text["seller_leg"]=pair.pick.Id;
                prepared.Text["local_leg"]=pair.last.Id;
                prepared.Text["controller"]=closed.Jurisdictions[broker].Controller;
                prepared.Text["collector"]=closed.Jurisdictions[broker].Collector;
                prepared.Text["status"]="ready";
                prepared.Numbers["cut"]=review.N("decided");
                prepared.Numbers["worked_day"]=day;
                prepared.Numbers["input_through"]=closed.Day;
                prepared.Numbers["seconds"]=WorkLength;
                prepared.Numbers["through"]=Math.Min(review.N("through"),
                    Math.Min(pair.request.Values.N("post_sent_day"),pair.offer.Values.N("post_sent_day"))+90);
                prepared.Refs.Add(pair.request.Id);
                prepared.Refs.Add(pair.offer.Id);
                plan.Rows[key]=prepared;
            }
        }

        // A completed review may ask the seller for new terms on the next
        // opening. Repeated road closures do not create new work, money or
        // duplicate enquiries. A replacement report cancels a stale draft.
        private void SendIntroductions(int day,WorldState closed,DomainState plan,SortedDictionary<string,long> room)
        {
            if (!UsesIntroductions || closed.Month==0) return;
            foreach(var p in WithPrefix(closed.Domains[DayFrame],Introductions))
            {
                if (p.Value.S("status")!="ready") continue;
                var note=EnvironmentRules.CloneRecord(p.Value);
                plan.Rows.Add(p.Key,note);
                string via=note.S("via");
                var office=closed.Jurisdictions[via];
                bool Replaced(Observation n)=>!HeardOffer(n,via,day) ||
                    !closed.Known.TryGetValue(PostKey(n),out var newest) || newest.Id!=n.Id;
                var lack=closed.SignalPools[note.Refs[0]];
                var supply=closed.SignalPools[note.Refs[1]];
                if(day>note.N("through") || office.Controller!=note.S("controller") || office.Collector!=note.S("collector") ||
                    !CanIntroduce(closed,via,day) || Replaced(lack) || Replaced(supply))
                {
                    note.Text["status"]="lapsed";
                    continue;
                }
                var row=GrainContact(opening.Routes[note.S("local_leg")]);
                if (row==null) throw new InvalidOperationException("Missing market for introduction");
                row.Text["purpose"]=Introduced;
                foreach(var k in new[]{"via","seller","seller_leg","local_leg"})row.Text[k]=note.S(k);
                row.Text["broker_leg"]=GrainReturn(opening.Routes[note.S("seller_leg")]).Id;
                row.Text["out"]=Key(Introduced,via,Number(day));
                row.Text["basis"]=Key("public_market_inquiry",via,Number(day));
                row.Text["demand_report"]=lack.Id;
                row.Text["supply_report"]=supply.Id;
                row.Numbers["worked_day"]=note.N("worked_day");
                row.Numbers["inquiry_day"]=day;
                foreach(string k in new[]{"food_need","local_need","buying_budget"})row.Numbers[k]=lack.Values.N(k);
                if(!SendGrainLetter(day,plan,room,row,row.S("broker_leg"),"inquiry"))continue;
                plan.Rows.Add(GrainOrder+row.S("out"),row);
                note.Text["status"]="sent";
                note.Text["ticket"]=row.S("out");
                note.Numbers["sent_day"]=day;
            }
        }

        private bool IntroductionProof(Record row)
        {
            if (!UsesIntroductions || !state.SignalPools.TryGetValue(row.S("demand_report"),out var need) ||
                !state.SignalPools.TryGetValue(row.S("supply_report"),out var offer))return false;
            string broker=row.S("via");
            int day=checked((int)row.N("inquiry_day"));
            return need.Values.S("region")==row.S("buyer") && offer.Values.S("region")==row.S("seller") &&
                HeardOffer(need,broker,day) && HeardOffer(offer,broker,day) &&
                need.Values.N("post_readable_day")<=row.N("worked_day") &&
                offer.Values.N("post_readable_day")<=row.N("worked_day") &&
                need.Values.N("food_need")==row.N("food_need") &&
                need.Values.N("buying_budget")==row.N("buying_budget") &&
                need.Values.N("local_need")==row.N("local_need") && offer.Values.N("grain")>0 &&
                offer.Values.S("post_edge/0")==row.S("seller_leg") &&
                GrainMarket.Emergency(need.Values) && need.Id!=offer.Id;
        }

        private void ValidateIntroductions(DomainState frame)
        {
            foreach (var pair in WithPrefix(frame,Introductions))
            {
                var row=pair.Value;
                string via=row.S("via");
                long work=row.N("worked_day");
                if (pair.Key!=Introductions+via || row.Refs.Count!=2 || row.N("input_through")!=work-1 ||
                    work<=row.N("cut") || work>state.Day || row.N("seconds")!=WorkLength ||
                    row.N("sent_day")>state.Day || row.N("sent_day")>0 && row.N("sent_day")<=work ||
                    work==state.Day && frame.Rows[LevyDesk+via].N("introduction_today")!=1)
                    throw new InvalidDataException("Invalid local intermarket review");
                for(int i=0;i<2;i++)
                    if(!state.SignalPools.TryGetValue(row.Refs[i],out var n) || !HeardOffer(n,via,(int)work) ||
                        n.Values.S("region")!=row.S(i==0?"buyer":"seller"))
                        throw new InvalidDataException("Missing delivered regional evidence");
            }
        }

        private void ReadIntroductions(DomainState view)
        {
            var source=OpenDayPhase==0?LatestClose.Domains[DayFrame]:reservedDay;
            foreach(var pair in WithPrefix(source,Introductions))
            {
                var row=EnvironmentRules.CloneRecord(pair.Value);
                if (OpenDayPhase!=0 && row.N("worked_day")==OpenDayPhase && secondInDay<WorkClose)
                {
                    row.Numbers["seconds"]=ProductiveSeconds(secondInDay);
                    row.Text["status"]=secondInDay<Morning?"assigned":"working";
                }
                if (OpenDayPhase!=0 && row.N("sent_day")==OpenDayPhase)
                    row=EnvironmentRules.CloneRecord(LatestClose.Domains[DayFrame].Rows[pair.Key]);
                view.Rows.Add(pair.Key,row);
            }
        }
    }
}
