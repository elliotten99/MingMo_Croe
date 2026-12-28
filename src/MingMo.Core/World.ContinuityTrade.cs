using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // A seller offers one indivisible piece to its direct contacts. Every
        // copy names the same locked piece. The post carries no private limit.
        // Physical ownership stays with the seller until a timely inspection.
        private const string TradeMarket="trade/market/", TradeOffer="trade/offer/",
            TradePost="trade/post/", TradeBook="trade/buyer/", TradeUse="trade/use/",
            TradeNotice="trade/review/";

        private static IEnumerable<Record> TradeRows(DomainState plan,string prefix) =>
            plan.Rows.Where(p=>p.Key.StartsWith(prefix,StringComparison.Ordinal)).Select(p=>p.Value);

        private Record TradePolicy(string id)
        {
            if(!options.Parameters.TryGetValue("v5/trade/"+id,out var setting))return new Record();
            if(setting==null || setting.Text.Count!=0 || setting.Refs.Count!=0 || setting.Numbers.Any(p=>p.Value<0 ||
                (p.Key!="opening_reference" && p.Key!="spending_limit" &&
                    (p.Key!="recognizes" && p.Key!="report_excess" || p.Value>1))))
                throw new ArgumentException("Invalid synthetic cloth terms for "+id);
            return setting;
        }

        private void PlanTradeDay(int day,WorldState closed,DomainState plan,SortedDictionary<string,long> room)
        {
            if(!closed.Domains.TryGetValue("nonfarm",out var industry) || closed.Month==0)return;
            foreach(var p in closed.Domains[DayFrame].Rows)
            {
                if(!p.Key.StartsWith("trade/",StringComparison.Ordinal))continue;
                // Do not retire an invoice while the remittance is delayed.
                if(p.Value.N("keep_through",long.MaxValue)<day && p.Value.N("remaining")==0 &&
                    (!p.Key.StartsWith(TradeUse,StringComparison.Ordinal) || p.Value.N("paid_day")>0) &&
                    (!p.Key.StartsWith(TradeNotice,StringComparison.Ordinal) || p.Value.N("received_day")<day-1))continue;
                plan.Rows.Add(p.Key,WorldSave.Copy(p.Value));
            }
            var offers=TradeRows(plan,TradeOffer).ToArray();
            var letters=TradeRows(plan,TradePost).ToArray();
            var reviews=TradeRows(plan,TradeNotice).ToArray();
            foreach(var offer in offers)
            {
                var post=letters.Where(x=>x.S("version")==offer.S("version")).ToArray();
                if(offer.N("excess_sent_day")==day-1)offer.Numbers["excess_received_day"]=day;
                foreach(var ticket in post)AdvanceTradePost(day,plan,room,offer,ticket);
                if(offer.N("close_day")==day)AwardCloth(day,plan,room,offer,post);
                if(offer.N("finished_day")>0 && offer.N("finished_day")<day)
                    RepriceCloth(day,plan,offer,post);
            }

            foreach(var receipt in reviews)
            {
                if(receipt.N("received_day")!=0 || receipt.S("edge")=="")continue;
                if(receipt.N("remaining")>0)
                {
                    if(TravelTradeLeg(day,plan,receipt))receipt.Numbers["received_day"]=day;
                }
                else if(StartTradeLeg(day,plan,room,receipt,receipt.S("edge")))
                    receipt.Numbers["sent_day"]=day;
            }

            PlanCraftKnowledge(day,plan,letters,reviews);

            foreach(string id in opening.Regions.Keys)
            {
                var board=plan.Row(TradeMarket+id);
                if(!plan.Rows.ContainsKey(TradeOffer+id))
                    QuoteCloth(day,id,plan,room,industry.Rows[id],board);
            }

            foreach(var group in letters.Where(x=>x.S("stage")=="visible" && x.N("heard_day")<day
                && x.N("close_day")>day).GroupBy(x=>x.S("buyer"),StringComparer.Ordinal))
            {
                string id=group.Key;
                var mail=group.Where(x=>CanDispatch(BookingAt(day,MarketIssue),room,x.S("back")) && day+x.N("back_days")<x.N("close_day")).ToArray();
                if(mail.Length==0)
                {
                    var waiting=plan.Row(TradeBook+id);
                    waiting.Text["result"]=group.Any(x=>day+x.N("back_days")<x.N("close_day"))?
                        "NoReturnSpace":"TooLate";
                    waiting.Numbers["day"]=day;
                    continue;
                }
                var history=TradeRows(plan,TradeUse).Where(x=>x.S("buyer")==id && x.N("accepted_day")<day).ToArray();
                // A piece arriving or a refund credited in P2 is not visible
                // in today's buyer cut. Count closed, unreceived orders only.
                long pending=TradeRows(closed.Domains[DayFrame],TradePost).Count(x=>x.S("buyer")==id &&
                    x.N("escrow")>0 && x.N("accepted_day")==0);
                var board=plan.Row(TradeMarket+id);
                bool selling=board.N("quoted_day")>(day-1)/30*30 || plan.Rows.ContainsKey(TradeOffer+id);
                var cash=plan.Rows["local/"+id];
                var diary=plan.Row(TradeBook+id);
                var (bid,authorized)=ClothDemand.Decide(day,closed.Accounts[id],cash,TradePolicy(id),
                    diary,mail,history,pending,selling);
                if(bid!=null)
                {
                    long total=bid.N("total");
                    if(ApproveLocal(plan,day,MarketIssue,id,bid.S("seller"),"cloth_bid",bid.S("version"),
                        total,authorized,diary))
                    {
                        Add(cash,"available_cash",-total);
                        bid.Text["tier"]=diary.S("tier");
                        bid.Numbers["escrow"]=total;
                        bid.Numbers["ordered_day"]=day;
                        diary.Text["result"]="Ordered";
                        diary.Text["last_order"]=bid.S("version");
                    }
                    else diary.Text["result"]="NoSigner";
                }
                foreach(var ticket in mail.OrderByDescending(x=>x.N("escrow")))
                {
                    // Leave a blocked bid visible for another sitting. Genuine
                    // refusals need no new authority and may still travel.
                    if(ticket==bid && ticket.N("ordered_day")!=day)continue;
                    if(!StartTradeLeg(day,plan,room,ticket,ticket.S("back")))
                    {
                        if(ticket.N("escrow")>0)throw new InvalidOperationException("No return space for a signed order");
                        continue;
                    }
                    ticket.Text["stage"]="reply";
                    ticket.Numbers["replied_day"]=day;
                }
            }
        }

        private bool StartTradeLeg(int day,DomainState plan,SortedDictionary<string,long> room,Record leg,string edge,
            int issue=MarketIssue)
        {
            long at=BookingAt(day,issue);
            if(!CanDispatch(at,room,edge))
            {
                // An existing consignment or remittance can be stranded.
                // Prospective contacts and unfunded quotes are probes only.
                if(leg.S("stage")=="return_due" || leg.S("stage")=="remit_due" ||
                    leg.S("stage")=="reply_due" && leg.N("escrow")>0)
                    DeniedCarrier(plan,room,edge,at);
                return false;
            }
            DebitCorridor(room,edge,1);
            var road=plan.Row("road/"+edge);
            Add(road,"load",1);
            Add(road,"new_load",1);
            leg.Text["edge"]=edge;
            leg.Numbers["leg_start_day"]=day;
            leg.Numbers["leg_stalled_days"]=leg.Numbers["leg_stopped_seconds"]=0;
            leg.Numbers["leg_arrived_at"]=0;
            leg.Numbers["leg_days"]=leg.Numbers["remaining"]=opening.Routes[edge].TravelDays;
            return true;
        }

        private bool TravelTradeLeg(int day,DomainState plan,Record leg,string kind="post")
        {
            var path=LetterPath(leg);
            var position=TravelToday(plan,day,path,CloseAt(leg.N("leg_start_day")),leg.N("leg_stopped_seconds"),kind,1,leg);
            Add(leg,"stalled_days",DaysRequired(position.Lost)-leg.N("leg_stalled_days"));
            leg.Numbers["leg_stalled_days"]=DaysRequired(position.Lost);
            leg.Numbers["leg_stopped_seconds"]=position.Lost;
            leg.Numbers["remaining"]=DaysRequired(position.Remaining);
            if(position.Remaining==0)
            {
                leg.Numbers["leg_arrived_at"]=position.Arrival;
                return true;
            }
            // Previous P2 reserved the shared physical corridor already.
            foreach(string edge in atlas==null?path.Skip(position.Leg):path.Take(1))Add(plan.Row("road/"+edge),"load",1);
            return false;
        }

        private void QuoteCloth(int day,string id,DomainState plan,SortedDictionary<string,long> room,
            Record stock,Record board)
        {
            if(board.N("review_after")>day)return;
            if(wearEnabled && LatestClose.Accounts[id].Cloth<=plan.Rows["local/"+id].N(WearClock.Need))
            {
                board.Text["result"]="HeldForHouseholds";
                return;
            }
            string grade=null;
            foreach(string item in new[]{"named","fine","coarse","unknown"})
            {
                // Imports are for use. Until home or public issue they are a
                // tagged subset of account cloth, never another sale pool.
                long tagged=TradeRows(plan,TradeUse).Count(p=>p.S("buyer")==id &&
                    p.S("grade")==item && p.N("used_day")==0);
                if(stock.N("v5/sale/"+item)>tagged){grade=item;break;}
            }
            if(grade==null)
            {
                board.Text["result"]="NoSurplus";
                board.Numbers["review_after"]=checked((long)((day-1)/30+1)*30+1);
                return;
            }
            var cash=plan.Rows["local/"+id];
            if(cash.N("available_cash")<ClothDemand.Bond)
            {
                board.Text["result"]="NoBond";
                return;
            }
            var routes=opening.Routes.Values.Where(e=>e.Origin==id &&
                opening.Regions[id].MarketContacts.Contains(e.Destination) && CanDispatch(BookingAt(day,MarketIssue),room,e.Id))
                .GroupBy(e=>e.Destination,StringComparer.Ordinal)
                .Select(g=>g.OrderBy(e=>e.TravelDays).ThenBy(e=>e.Id,StringComparer.Ordinal).First());
            var copies=new List<Record>();
            string version=id+"/"+Number(day);
            string kind=ClothDemand.Ordinary(grade)?"ordinary":grade;
            int step=checked((int)board.N("step/"+kind));
            long ask=TradeRules.Ask(ClothDemand.CostBasis,step).Ceiling();
            long close=day;
            foreach(var route in routes)
            {
                var back=opening.Routes.Values.Where(e=>e.Origin==route.Destination && e.Destination==id &&
                    (atlas==null?CanDispatch(BookingAt(day,MarketIssue),room,e.Id):e.Listed && !options.BlockedRoutes.Contains(e.Id)))
                    .OrderBy(e=>e.TravelDays).ThenBy(e=>e.Id,StringComparer.Ordinal).FirstOrDefault();
                if(back==null)continue;
                // Multiple contacts receive copies of one market offer. The
                // bond is due once, before the first copy claims a courier.
                if(copies.Count==0 && !ApproveLocal(plan,day,MarketIssue,id,Key("cloth_market",id),
                    "cloth_offer",version,ClothDemand.Bond,cash.N("available_cash"),board))
                {
                    board.Text["result"]="NoSigner";
                    return;
                }
                var letter=new Record();
                if(!StartTradeLeg(day,plan,room,letter,route.Id))continue;
                long fee=1+(route.TravelDays-1)/7;
                letter.Text["version"]=version;
                letter.Text["seller"]=id;
                letter.Text["buyer"]=route.Destination;
                letter.Text["grade"]=grade;
                letter.Text["out"]=route.Id;
                letter.Text["back"]=back.Id;
                letter.Text["stage"]="quote";
                letter.Numbers["ask"]=ask;
                letter.Numbers["fee"]=fee;
                letter.Numbers["total"]=checked(ask+fee);
                letter.Numbers["sent_day"]=day;
                letter.Numbers["days"]=route.TravelDays;
                letter.Numbers["back_days"]=back.TravelDays;
                close=Math.Max(close,(long)day+route.TravelDays+back.TravelDays+2);
                copies.Add(letter);
                plan.Rows.Add(TradePost+route.Id,letter);
            }
            if(copies.Count==0)
            {
                board.Text["result"]="NoRoute";
                return;
            }
            foreach(var ticket in copies)
            {
                ticket.Numbers["close_day"]=close;
                ticket.Numbers["deliver_by"]=checked(close+ticket.N("days")+2);
            }
            cash.Numbers["available_cash"]-=ClothDemand.Bond;
            var offer=plan.Row(TradeOffer+id);
            offer.Text["version"]=version;
            offer.Text["seller"]=id;
            offer.Text["grade"]=grade;
            offer.Text["kind"]=kind;
            offer.Numbers["bond"]=ClothDemand.Bond;
            offer.Numbers["cloth"]=1;
            offer.Numbers["synthetic_cost_basis"]=ClothDemand.CostBasis;
            offer.Numbers["ask"]=ask;
            offer.Numbers["step"]=step;
            offer.Numbers["quoted_day"]=day;
            offer.Numbers["close_day"]=close;
            AttachCraft(plan,offer,copies);
            board.Text["result"]="Quoted";
            board.Text["version"]=version;
            board.Numbers["quoted_day"]=day;
            board.Numbers["ask"]=ask;
            Add(board,"total_quotes",1);
        }

        private void AwardCloth(int day,DomainState plan,SortedDictionary<string,long> room,
            Record offer,Record[] post)
        {
            var arrived=post.Where(x=>x.N("broker_day")>0 && x.N("broker_day")<day).ToArray();
            var valid=arrived.Where(x=>x.N("escrow")==x.N("total") && CanDispatch(BookingAt(day,MarketIssue),room,x.S("out")))
                .Select(x=>new TradeClaim(x.S("version")+"/"+x.S("buyer"),x.S("buyer"),
                    x.S("tier")=="L1"?21:31,1)).ToArray();
            var board=plan.Rows[TradeMarket+offer.S("seller")];
            var awards=TradeRules.Allocate(offer.N("cloth"),valid,board.N("total_shipped"));
            // A funded request denied only by transport is not a refusal.
            offer.Numbers["all_replied"]=arrived.Length==post.Length &&
                arrived.All(x=>x.N("escrow")==0 || CanDispatch(BookingAt(day,MarketIssue),room,x.S("out")))?1:0;
            var winner=post.SingleOrDefault(x=>awards.TryGetValue(x.S("buyer"),out long n) && n==1);
            if(winner==null)
            {
                foreach(var bid in arrived.Where(x=>x.N("escrow")>0 && x.N("escrow")==x.N("total")))
                    DeniedCarrier(plan,room,bid.S("out"),BookingAt(day,MarketIssue));
                offer.Numbers["finished_day"]=day;
                offer.Numbers["withdrawn_day"]=day;
                offer.Numbers["cloth"]=offer.Numbers["bond"]=0;
                board.Text["result"]=arrived.Any(x=>x.N("escrow")>0)?"Congested":
                    arrived.Length<post.Length?"Expired":"Declined";
                Add(board,"total_withdrawn",1);
                return;
            }
            if(!StartTradeLeg(day,plan,room,winner,winner.S("out")))
                throw new InvalidOperationException("Award exceeds the reserved road");
            winner.Numbers["departed_day"]=day;
            winner.Text["stage"]="cargo";
            offer.Numbers["departed_day"]=day;
            offer.Text["consignee"]=winner.S("buyer");
            // A local broker sends a separate excess-order report. The person
            // setting the next price cannot inspect the losing applications.
            bool excess=arrived.Any(x=>x!=winner && x.N("escrow")==x.N("total") && CanDispatch(BookingAt(day,MarketIssue),room,x.S("out")));
            if(excess && TradePolicy(offer.S("seller")).N("report_excess",1)==1)
                offer.Numbers["excess_sent_day"]=day;
            Add(board,"total_shipped",1);
            board.Text["result"]="Shipped";
        }

        private void AdvanceTradePost(int day,DomainState plan,SortedDictionary<string,long> room,
            Record offer,Record letter)
        {
            string stage=letter.S("stage");
            // Escrow sits at the buyer. The published deadline releases a
            // losing or expired authorization locally, even if mail is lost.
            if(letter.N("escrow")>0 && letter.N("accepted_day")==0 && day>letter.N("deliver_by"))
                ReleaseEscrow(day,letter);
            if(stage=="remit_due" || stage=="return_due")
            {
                if(StartTradeLeg(day,plan,room,letter,letter.S("back")))
                {
                    letter.Text["stage"]=stage=="remit_due"?"remit":"return";
                    letter.Numbers["return_sent_day"]=day;
                }
                else Add(letter,"waiting_days",1);
                return;
            }
            string kind=stage=="cargo" || stage=="return"?"goods":stage=="remit"?"money":"post";
            if(letter.N("remaining")==0 || !TravelTradeLeg(day,plan,letter,kind))return;
            switch(stage)
            {
                case "quote":
                    letter.Text["stage"]="visible";
                    letter.Numbers["heard_day"]=day;
                    break;
                case "reply":
                    letter.Text["stage"]="broker";
                    letter.Numbers["broker_day"]=day;
                    break;
                case "cargo":
                    letter.Numbers["arrived_day"]=day;
                    if(letter.S("version")!=offer.S("version") || !CraftRules.SamePiece(offer,letter))
                        throw new InvalidOperationException("Cargo does not identify its original piece");
                    if(day>letter.N("deliver_by"))
                    {
                        letter.Numbers["rejected_day"]=day;
                        letter.Text["stage"]="return_due";
                        letter.Numbers["compensation"]=offer.N("bond");
                        offer.Numbers["bond"]=0;
                        break;
                    }
                    if(letter.N("escrow")!=letter.N("total") || letter.N("ask")!=offer.N("ask"))
                        throw new InvalidOperationException("Acceptance exceeds the guaranteed price");
                    offer.Numbers["cloth"]=0;
                    letter.Numbers["accepted_day"]=day;
                    letter.Text["stage"]="remit_due";
                    break;
                case "remit":
                    letter.Numbers["paid_day"]=day;
                    letter.Numbers["paid"]=letter.N("escrow");
                    letter.Numbers["escrow"]=0;
                    letter.Text["stage"]="paid";
                    offer.Numbers["receipt_day"]=offer.Numbers["finished_day"]=day;
                    offer.Numbers["paid"]=letter.N("paid");
                    offer.Numbers["bond"]=0;
                    break;
                case "return":
                    letter.Text["stage"]="returned";
                    offer.Numbers["returned_day"]=offer.Numbers["finished_day"]=day;
                    offer.Numbers["cloth"]=0;
                    break;
                default: throw new InvalidOperationException("Unknown trade leg "+stage);
            }
        }

        private static void ReleaseEscrow(int day,Record letter)
        {
            letter.Numbers["refunded_day"]=day;
            letter.Numbers["refund"]=letter.N("escrow");
            letter.Numbers["escrow"]=0;
        }

        private void RepriceCloth(int day,DomainState plan,Record offer,Record[] post)
        {
            var board=plan.Rows[TradeMarket+offer.S("seller")];
            if(offer.N("reviewed_day")==0)
            {
                bool shipped=offer.N("departed_day")>0;
                long reported=offer.N("excess_received_day");
                int next=TradeRules.NextStep(checked((int)offer.N("step")),shipped,
                    offer.N("paid")>0,offer.N("receipt_day")>0,reported>0 && reported<day,
                    offer.N("all_replied")==1);
                board.Numbers["step/"+offer.S("kind")]=next;
                board.Numbers["review_day"]=day;
                board.Numbers["review_receipt_day"]=offer.N("receipt_day");
                board.Numbers["review_excess_day"]=reported;
                board.Text["review_version"]=offer.S("version");
                offer.Numbers["reviewed_day"]=day;
            }
            // P2 still needs today's refund row, even when the last hold
            // was just released and the offer was reviewed several days ago.
            // A last outstanding copy arriving later today cannot free
            // this seller to post a new bond at the morning market.
            if(post.Any(x=>x.N("remaining")>0 || x.N("escrow")>0 || x.N("refunded_day")==day ||
                atlas!=null && x.N("leg_arrived_at")>CloseAt(day-1)))return;
            plan.Rows.Remove(TradeOffer+offer.S("seller"));
            foreach(var letter in post)plan.Rows.Remove(TradePost+letter.S("out"));
        }

        // P1 describes custody after this day. P2 applies debits first. Detach
        // the textile projection so an atomic retry cannot see these writes.
        private void ApplyTradeDay(int day,WorldState closed,DomainState plan)
        {
            if(!closed.Domains.TryGetValue("nonfarm",out var industry))return;
            var newlyOffered=TradeRows(plan,TradeOffer).Where(p=>p.N("quoted_day")==day).ToArray();
            if(newlyOffered.Length>0)state.Domains["nonfarm"]=WorldSave.Copy(industry);
            foreach(var offer in newlyOffered)
            {
                string id=offer.S("seller");
                if(!ConfirmLocal(plan.Rows[TradeMarket+id],day,MarketIssue,id,Key("cloth_market",id),
                    "cloth_offer",offer.S("version"),offer.N("bond")) || offer.N("bond")!=ClothDemand.Bond)
                    throw new InvalidOperationException("Unmatched cloth offer authorization");
                HoldTradeCash(state.Accounts[id],ClothDemand.Bond);
                PostTradeCloth(id,offer.S("grade"),-1);
            }
            foreach(var letter in TradeRows(plan,TradePost))
            {
                if(letter.N("ordered_day")!=day)continue;
                string id=letter.S("buyer");
                if(!ConfirmLocal(plan.Rows[TradeBook+id],day,MarketIssue,id,letter.S("seller"),
                    "cloth_bid",letter.S("version"),letter.N("escrow")))
                    throw new InvalidOperationException("Unmatched cloth bid authorization");
                HoldTradeCash(state.Accounts[id],letter.N("escrow"));
            }
        }

        private static void HoldTradeCash(Account holder,long amount)
        {
            if(amount<=0 || amount>UntaggedCapital(holder))throw new InvalidOperationException("Overdrawn cloth account");
            holder.Silver-=amount;
        }

        private void PostTradeCloth(string region,string grade,long amount)
        {
            var account=state.Accounts[region];
            var local=state.Domains["nonfarm"].Rows[region];
            TextileLedger.Transfer(local,grade,amount);
            account.Cloth=checked(account.Cloth+amount);
            TextileLedger.Validate(local,account);
        }

        private void DeliverTradeDay(int day,DomainState plan)
        {
            if(!state.Domains.TryGetValue("nonfarm",out var industry))return;
            // The batch just consumed old cloth. Receipts below arrive too
            // late to enter this batch, to be reviewed, or to be sold again.
            if(day%30==0)
            {
                ObserveClothUse(day,plan,industry);
                CloseCraftMonth(day,plan,industry);
            }
            bool detached=false;
            void Receive(string id,string grade)
            {
                if(!detached)
                {
                    state.Domains["nonfarm"]=WorldSave.Copy(industry);
                    detached=true;
                }
                PostTradeCloth(id,grade,1);
            }
            void Credit(string id,long amount)
            {
                var a=state.Accounts[id];
                a.Silver=checked(a.Silver+amount);
            }

            foreach(var offer in TradeRows(plan,TradeOffer).ToArray())
            {
                string seller=offer.S("seller");
                var board=plan.Rows[TradeMarket+seller];
                if(offer.N("withdrawn_day")==day || offer.N("returned_day")==day)
                {
                    Receive(seller,offer.S("grade"));
                    ReturnCraft(plan,offer);
                }
                if(offer.N("withdrawn_day")==day || offer.N("receipt_day")==day)
                    Credit(seller,ClothDemand.Bond);
                if(offer.N("returned_day")==day)
                {
                    board.Text["result"]="Returned";
                    Add(board,"total_returned",1);
                }
            }
            foreach(var letter in TradeRows(plan,TradePost).ToArray())
            {
                string buyer=letter.S("buyer"),seller=letter.S("seller");
                if(letter.N("refunded_day")==day)
                {
                    Credit(buyer,letter.N("refund"));
                    var diary=plan.Rows[TradeBook+buyer];
                    Add(diary,"total_refunded",letter.N("refund"));
                    diary.Numbers["refund_day"]=day;
                    diary.Text["refund_version"]=letter.S("version");
                }
                if(letter.N("rejected_day")==day)
                {
                    Credit(buyer,letter.N("compensation"));
                    Add(plan.Rows[TradeBook+buyer],"total_rejected",1);
                }
                if(letter.N("accepted_day")==day)
                {
                    Receive(buyer,letter.S("grade"));
                    var purchase=plan.Row(TradeUse+letter.S("version"));
                    foreach(string field in new[]{"buyer","seller","grade","version","tier"})
                        purchase.Text[field]=letter.S(field);
                    foreach(string field in new[]{"accepted_day","total","fee","ordered_day","departed_day"})
                        purchase.Numbers[field]=letter.N(field);
                    CraftRules.CopyEvidence(letter,purchase);
                    Add(plan.Rows[TradeBook+buyer],"total_accepted",1);
                }
                if(letter.N("paid_day")==day)
                {
                    // The regional account includes the local carrier. Show
                    // freight separately, credit the combined remittance once.
                    Credit(seller,letter.N("paid"));
                    ConfirmCraft(plan,letter);
                    var board=plan.Rows[TradeMarket+seller];
                    Add(board,"total_paid",letter.N("paid"));
                    Add(board,"total_freight",letter.N("fee"));
                    board.Text["result"]="Paid";
                    board.Text["paid_version"]=letter.S("version");
                    board.Numbers["paid_day"]=day;
                    board.Numbers["last_paid"]=letter.N("paid");
                    plan.Rows[TradeUse+letter.S("version")].Numbers["paid_day"]=day;
                }
            }
        }

        private void ObserveClothUse(int day,DomainState plan,DomainState industry)
        {
            // Imported pieces have first claim within their physical grade in
            // the next actual issue. A public allotment is not household use.
            var pending=TradeRows(plan,TradeUse).Where(x=>x.N("used_day")==0)
                .GroupBy(x=>(Buyer:x.S("buyer"),Grade:x.S("grade"))).ToArray();
            foreach(var group in pending)
            {
                string id=group.Key.Buyer,grade=group.Key.Grade;
                var physical=industry.Rows[id];
                long home=physical.N("v5/home/"+grade),office=physical.N("v5/public/"+grade);
                long left=group.LongCount();
                foreach(var item in group.OrderBy(x=>x.N("accepted_day")).ThenBy(x=>x.S("version"),StringComparer.Ordinal))
                {
                    if(home+office==0)break;
                    left--;
                    item.Numbers["used_day"]=day;
                    item.Numbers["keep_through"]=checked(day+ClothDemand.MemoryDays);
                    item.Text["use_basis"]=state.Batches[state.Month].Id;
                    if(home==0)
                    {
                        office--;
                        item.Text["used_for"]="public";
                        continue;
                    }
                    home--;
                    item.Text["used_for"]="home";
                    Add(plan.Rows[TradeBook+id],"total_used",1);
                    InspectCraft(day,plan,item);
                    void Report(string recipient,string edge)
                    {
                        var notice=plan.Row(TradeNotice+item.S("version")+"/"+recipient);
                        notice.Text["version"]=item.S("version");
                        notice.Text["grade"]=grade;
                        notice.Text["source"]=id;
                        notice.Text["recipient"]=recipient;
                        notice.Text["edge"]=edge;
                        notice.Numbers["used_day"]=day;
                        notice.Numbers["keep_through"]=item.N("keep_through");
                        ReportCraft(item,notice);
                        if(edge=="")notice.Numbers["received_day"]=day;
                    }
                    Report(id,"");
                    if(item.N("attributed")==1)
                        foreach(var route in opening.Routes.Values.Where(r=>r.Origin==id &&
                            opening.Regions[id].MarketContacts.Contains(r.Destination)))
                            Report(route.Destination,route.Id);
                }
                if(left>physical.N("v5/cloth/"+grade))
                    throw new InvalidOperationException("Unmatched imported cloth after monthly issue");
            }
        }

        private void TradeCustody(Record result)
        {
            if(!state.Domains.TryGetValue(DayFrame,out var frame))return;
            foreach(var offer in TradeRows(frame,TradeOffer))
            {
                Add(result,"cloth",offer.N("cloth"));
                Add(result,"silver",offer.N("bond"));
            }
            foreach(var letter in TradeRows(frame,TradePost))Add(result,"silver",letter.N("escrow"));
        }
    }
}
