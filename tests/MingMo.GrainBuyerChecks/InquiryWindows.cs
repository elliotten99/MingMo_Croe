using System.Reflection;
using MingMo.Core;

// Isolate the proposal at a review. No courier is free, so a competing
// request is observable as an intent without creating a second journey.
static class InquiryWindows
{
    public static void Check()
    {
        const int day=86;
        const string home="nanjing", edge="jianghuai>nanjing", ask="grain_outreach/"+edge;
        var world=Game.OpenWorld(new WorldOptions { StartYear=1627 });
        var map=world.ReadWorldMap().Rows;
        var propose=typeof(World).GetMethod("SeekLocalGrain",BindingFlags.Instance|BindingFlags.NonPublic)
            .CreateDelegate<Action<int,WorldState,DomainState,SortedDictionary<string,long>>>(world);
        var closed=new WorldState { Day=day-1, Month=2, Accounts=world.State.Accounts };
        var prior=closed.Domains[World.DayFrame]=new DomainState();
        foreach(string id in closed.Accounts.Keys)prior.Row("local/"+id).Numbers["house_light_fit"]=1;

        void Compare(string label, string source, int due, bool expectAsk, string purpose="", bool forwarded=false, long present=1)
        {
            var frame=new DomainState();
            foreach(string id in closed.Accounts.Keys)
            {
                frame.Row("local/"+id).Numbers["house_light_fit"]=1;
                frame.Row("granary/"+id);
            }
            var meal=frame.Rows["local/"+home].Numbers;
            meal["house_present_light"]=present;
            meal["emergency_days"]=30;
            meal["harvest_gap"]=63;
            meal["advance_warning"]=1;
            var book=frame.Rows["granary/"+home].Numbers;
            book["seek"]=63;
            book["budget"]=121;
            string outbound=source+">"+home, back=home+">"+source;
            long trip=map["edge/"+outbound].N("service_days")+1+map["edge/"+back].N("service_days");
            string ticket=purpose==""?outbound:purpose=="food_relief"?
                purpose+"/"+Uri.EscapeDataString(outbound):purpose+"/"+source+"/"+(due-trip);
            string key="granary/order/"+ticket;
            var old=frame.Row(key);
            old.Text["purpose"]=purpose;
            old.Text["stage"]="quote";
            old.Text["buyer"]=home;
            old.Text["seller"]=source;
            old.Text["out"]=ticket;
            old.Text["back"]=back;
            old.Text["local_leg"]=outbound;
            old.Numbers["inquiry_day"]=due-trip;
            if(forwarded)
            {
                old.Text["via"]=source;
                old.Text["seller"]="songjiang";
                old.Text["broker_leg"]=source+">songjiang";
                old.Text["seller_leg"]="songjiang>"+source;
            }
            var room=new SortedDictionary<string,long>();
            foreach(var k in map.Keys.Where(k=>k.StartsWith("edge/")))room[k.Substring(5)]=0;
            propose(day,closed,frame,room);
            bool asked=frame.Rows.TryGetValue(ask,out var vote);
            if(asked!=expectAsk || asked && (vote.S("choice")!="ask" || vote.S("result")!="no_service") ||
                !ReferenceEquals(frame.Rows[key],old) || old.N("inquiry_day")!=due-trip ||
                frame.Rows.Keys.Count(k=>k.StartsWith("granary/order/"))!=1)
                throw new InvalidOperationException("Unexpected alternative or replaced inquiry: "+label);
        }

        Compare("due tonight","suzhou",day,false);
        Compare("overdue","suzhou",day-1,true);
        Compare("last signer away","suzhou",day-1,false,present:0);
        prior.Rows["local/"+home].Numbers["house_light_fit"]=0;
        Compare("back at the desk","suzhou",day-1,true);
        prior.Rows["local/"+home].Numbers["house_light_fit"]=1;
        Compare("same service still occupied","jianghuai",day-1,false);
        Compare("signature at next decision","suzhou",day+9,false);
        Compare("signature misses next decision","suzhou",day+10,true);
        Compare("cargo misses meal","middle_yangtze",day+6,true);
        Compare("unheard introduction","suzhou",day,true,"market_introduction",true);
        Compare("local relief","suzhou",day,false,"food_relief");
        Compare("unheard referral","suzhou",day,false,"food_relief",true);
        Compare("late referral","suzhou",day-1,true,"food_relief",true);
        Compare("same service awaiting relief","jianghuai",day-1,false,"food_relief");
        Console.WriteLine("PASS local inquiry deadlines, occupied service, private introductions and relief referrals");
    }
}
