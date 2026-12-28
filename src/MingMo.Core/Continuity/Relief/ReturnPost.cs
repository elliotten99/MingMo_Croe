using System;
using System.IO;
using System.Linq;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string PostMandate="return_mandate/";
        private static string PostBasis(Record order) => Key(order.S("purchase_intent"),order.S("quote"),
            order.S("seller"),order.S("back"),Number(order.N("ordered_day")));

        // At close the signer knows the local posting failed. Authorize a
        // contingent fee, never a second purchase or a claim on grant money.
        // An old signature without this separate decision grants no authority.
        private void AuthorizeReturnPost(int day,DomainState frame)
        {
            if(!PersonalPurchases)return;
            foreach(var order in Orders(frame).Where(o=>o.S("stage")=="await_letter").ToArray())
            {
                if(IndirectGrain(order) || order.S("purchase_intent")=="")continue;
                string buyer=order.S("buyer"),edge=order.S("out");
                if(order.N("ordered_day")!=day)
                {
                    if(state.Domains[DayFrame].Rows.TryGetValue(PostMandate+edge,out var prior))
                        frame.Rows.Add(PostMandate+edge,EnvironmentRules.CloneRecord(prior));
                    continue;
                }
                var factor=frame.Rows[order.S("purchase_seat")];
                var signature=frame.Rows[GrainChoice+edge];
                if(signature.S("choice")!="sign" || signature.S("actor")!=factor.S("id") ||
                    signature.S("intent")!=order.S("purchase_intent") || signature.S("basis")!=order.S("quote") ||
                    signature.N("day")!=day || factor.S("id")!=order.S("subscriber"))
                    throw new InvalidOperationException("Missing grain subscription");
                long available=frame.Rows[Pantry+buyer].N("budget");
                if(available<1 || order.N("last_send_day")<day || !CanSignToday(frame,buyer) ||
                    !frame.Rows.TryGetValue(GrainSignature+edge,out var signed) ||
                    signed.S("authority/actor")!=factor.S("id") ||
                    !ConfirmLocal(signed,day,GrainSigning,buyer,order.S("seller"),"grain_order",
                        GrainOrderBasis(order),order.N("escrow")))continue;
                var local=frame.Rows["local/"+buyer];
                var actor=Outlook(factor,local,day,0);
                var approval=LocalChoice.Select(actor,day,buyer,"post_signed_order",new[]{
                    OptionFor("entrust","hire_return_courier",order.S("purchase_intent"),buyer,
                        Math.Min(4,order.N("requested"))+1,1,risk:1),
                    OptionFor("wait","await_carrier",edge,buyer,1,0,duty:1)});
                order.Text["return_choice"]=approval.S("choice");
                if(approval.S("choice")!="entrust")continue;
                long at=CloseAt(day);
                var mandate=new Commitment(approval.S("intent"),buyer,factor.S("id"),edge,"return_post",
                    PostBasis(order),1,at,at,CloseAt(order.N("last_send_day"))+1);
                if(!mandate.Allows(at,buyer,approval.S("actor"),edge,"return_post",PostBasis(order),1,available))
                    continue;
                // The limit is contingent until a returning courier accepts.
                mandate.Stamp(frame.Row(PostMandate+edge),at,0);
                order.Text["return_authority"]=approval.S("intent");
                order.Numbers["return_fee_limit"]=1;
            }
        }

        // A returning paid worker can carry one sealed order personally on
        // the existing charter. No new freight space or local hand is created.
        // Only the terminal desk can release the matching direct subscription.
        private void CollectReturnPost(int day,DomainState frame,Record crew)
        {
            string edge=crew.S("service"),buyer=crew.S("region");
            if(crew.Refs.Count!=1 || crew.N("step")+1!=atlas.Routes[edge].Steps.Length ||
                crew.S("reason_home")!="released" || crew.N("seconds_per_worker")==0 ||
                !frame.Rows.TryGetValue(GrainOrder+edge,out var order) ||
                order.S("buyer")!=buyer || order.S("seller")!=crew.S("origin") ||
                order.S("stage")!="await_letter" || order.N("last_send_day")<day ||
                !AuthorizedReturnPost(frame,order) ||
                order.N("order_sent_day")!=0 || order.N("escrow")<=0 ||
                order.N("held_silver")!=order.N("escrow") || IsClosed(order.S("back"),CloseAt(day)))return;

            var book=frame.Rows[Pantry+buyer];
            var account=state.Accounts[buyer];
            long free=FreePrivateCash(state,buyer)-NearObligations(frame,buyer,day);
            if(FrozenEstate(account) || book.N("budget")<1 || free<=Math.Max(2,account.Need/3))return;
            var receipt=frame.Rows[PostMandate+edge];
            var mandate=Commitment.Read(receipt);
            long available=Math.Min(book.N("budget"),free-Math.Max(2,account.Need/3));
            for(int i=0;i<crew.N("hands");i++)
            {
                string seat=crew.S("member/"+Number(i));
                var courier=frame.Rows[seat];
                if(courier.S("role")!="household" || courier.S("region")!=crew.S("origin") ||
                    courier.S("seat")!=seat || crew.Refs[0]!=edge)continue;
                long fee=courier.N("wage_floor");
                if(!mandate.Allows(CloseAt(day),buyer,order.S("subscriber"),edge,"return_post",
                    PostBasis(order),fee,available,receipt.N("authority/amount")))continue;
                // They know their own standing duties, not the household
                // ledger of either the host region or their distant home.
                var actor=new Record { Text={["id"]=courier.S("id")},
                    Numbers={["care"]=courier.N("care_basis")} };
                var answer=LocalChoice.Select(actor,day,crew.S("origin"),"return_service",new[]{
                    OptionFor("carry","deliver_order",order.S("return_authority"),buyer,fee,0),
                    OptionFor("leave","return_empty",edge,buyer,0,0,duty:1)});
                if(answer.S("choice")!="carry")continue;
                mandate.Stamp(receipt,CloseAt(day),fee);
                receipt.Text["courier"]=courier.S("id");
                receipt.Text["consent"]=answer.S("intent");
                account.Silver-=fee;
                Add(book,"budget",-fee);
                crew.Numbers["post_held"]=fee;
                crew.Text["post_order"]=GrainOrder+edge;
                crew.Text["post_authority"]=order.S("return_authority");
                crew.Text["post_courier"]=order.Text["return_courier"]=courier.S("seat");
                crew.Text["post_intent"]=order.Text["return_intent"]=answer.S("intent");
                order.Numbers["order_sent_day"]=day;
                order.Text["stage"]="return_post";
                return;
            }
        }

        private static void DeliverReturnPost(int day,DomainState frame,Record crew)
        {
            if(crew.S("post_order")=="")return;
            var order=frame.Rows[crew.S("post_order")];
            var courier=frame.Rows[crew.S("post_courier")];
            long fee=crew.N("post_held");
            if(order.S("stage")!="return_post" || order.S("return_authority")!=crew.S("post_authority") ||
                order.S("return_intent")!=crew.S("post_intent") || fee!=courier.N("wage_floor") ||
                crew.N("home_at")<=CloseAt(day-1) || crew.N("home_at")>CloseAt(day))
                throw new InvalidOperationException("Unverified return post");
            Add(courier,"earned",fee);
            Add(courier,"savings",fee);
            crew.Numbers["post_held"]=0;
            crew.Numbers["post_paid"]=order.Numbers["return_fee_paid"]=fee;
            order.Numbers["return_received_at"]=crew.N("home_at");
            order.Text["stage"]="order";
            ReceiveGrainLetter(day,order);
        }

        private static bool SignedPostTerms(Record order) =>
            !IndirectGrain(order) && order.N("ordered_day")>0 && order.S("subscriber")!="" &&
            order.S("purchase_intent")!="" && order.S("return_choice")=="entrust" &&
            order.S("return_authority")!="" && order.N("return_fee_limit")==1;

        private static bool AuthorizedReturnPost(DomainState frame,Record order)
        {
            if(!SignedPostTerms(order) || !frame.Rows.TryGetValue("local/"+order.S("buyer"),out var local) ||
                !frame.Rows.TryGetValue(PostMandate+order.S("out"),out var receipt))return false;
            var mandate=Commitment.Read(receipt);
            return mandate.Source==order.S("return_authority") && mandate.Limit==order.N("return_fee_limit") &&
                mandate.Issued==CloseAt(order.N("ordered_day")) && mandate.Known==mandate.Issued &&
                mandate.Until==CloseAt(order.N("last_send_day"))+1 && receipt.N("authority/amount")==0 &&
                mandate.Allows(CloseAt(local.N("day")),order.S("buyer"),order.S("subscriber"),order.S("out"),
                    "return_post",PostBasis(order),1,1);
        }

        private static void CheckReturnPost(DomainState frame,Record crew)
        {
            string key=crew.S("post_order");
            if(key=="" && crew.N("post_held")==0 && crew.N("post_paid")==0)return;
            bool delivered=crew.S("phase")=="home";
            bool aboard=false;
            for(int i=0;i<crew.N("hands");i++)
                if(crew.S("member/"+Number(i))==crew.S("post_courier"))aboard=true;
            if(!aboard || key!=GrainOrder+crew.S("service") || !frame.Rows.TryGetValue(key,out var order) ||
                !SignedPostTerms(order) || order.S("return_authority")!=crew.S("post_authority") ||
                order.S("return_courier")!=crew.S("post_courier") || order.S("return_intent")=="" ||
                order.S("return_intent")!=crew.S("post_intent") ||
                crew.N(delivered?"post_paid":"post_held")!=1 || crew.N(delivered?"post_held":"post_paid")!=0 ||
                CloseAt(order.N("order_sent_day"))!=crew.N("left_at") ||
                order.N("order_sent_day")<order.N("ordered_day") || order.N("order_sent_day")>order.N("last_send_day") ||
                order.S("buyer")!=crew.S("region") || order.S("seller")!=crew.S("origin") ||
                order.N("return_received_at")!=crew.N("home_at") || order.N("return_fee_paid")!=crew.N("post_paid") ||
                (delivered?order.S("stage")!="at_market":crew.S("phase")!="returning" || order.S("stage")!="return_post"))
                throw new InvalidDataException("Invalid returned order custody");
        }
    }
}
