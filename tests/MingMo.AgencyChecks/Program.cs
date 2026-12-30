using System;
using MingMo.Core.People.Agency;

static class Program
{
    static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    static void Main()
    {
        NightWatch();
        Drainage();
        Signal();
        Shelter();
        Independent.Run();
        FollowUp.Run();
        ChoiceChecks.Run();
        ObjectsChecks.Run();
        Console.WriteLine("PASS grouped tools: 2/4/8, rights, wear, hidden defect, contention");
        ConversationChecks.Run();
        Console.WriteLine("PASS offline agency + independent controls");
    }

    static void NightWatch()
    {
        var clock = new AgencyDay();
        var lin = clock.Join("Lin", "keeper", "hall");
        var qiu = clock.Join("Qiu", "relative", "hall");
        clock.Join("Yan", "guest", "hall");
        clock.Join("Wu", "visitor", "street");
        var hall = new PracticeWorld("hall", "chill", "smoke");
        qiu.Work.Care("chill", "warm");
        lin.Work.Care("smoke", "vented");
        lin.Work.Learn("open", "smoke", "vented", "hinge", 2);
        lin.Work.Learn("strike", "chill", "ember", "flint", 2);
        lin.Work.Learn("kindle", "ember", "warm", "tinder", 3);
        lin.Work.Learn("bank", "ember", "warm", "coal", 4, "stove");
        hall.Tool("hinge");
        hall.Tool("flint", singleUse: true);
        hall.Tool("tinder", sound: false, singleUse: true);
        hall.Tool("coal");
        clock.Willing("Lin", "warm");
        clock.Willing("Yan", "warm");
        clock.Elapse(1428);
        var half = clock.Ask("half", hall, "Qiu", "Lin", "warm", 1439, false);
        Check(half.HeardBy("Lin") == Hearing.Partial && half.Reply == Answer.None, "unfinished sentence");
        var ask = clock.Ask("night", hall, "Qiu", "Lin", "warm", 1439);
        Check(ask.ReactionOf("Yan") == Reaction.Interested && ask.HeardBy("Wu") == Hearing.Missed
            && ask.Reply == Answer.Accepted && !hall.Has("warm"), "local consent only");
        lin.Window("vented", 1439, "smoke stings");
        lin.Window("warm", 1450, "patient shivers");
        lin.AcceptException("warm", "vented", "patient shivers", "cough");
        Check(clock.Step("Lin", hall).Work == null && clock.Now == 1431, "hesitation costs time");
        hall.Set("cough", true);
        Check(clock.Step("Lin", hall).Work.Method == "open", "endorsed exception in view");
        Check(clock.Step("Lin", hall).Work.Method == "strike" && hall.Has("ember")
            && ask.State == PromiseState.Open, "intermediate is not performance");
        var failure = clock.Step("Lin", hall).Work;
        Check(!failure.Success && failure.Minutes == 3 && clock.Now == 1438 && hall.Has("ember")
            && !hall.Has("warm"), "failed fuel, sunk work");
        clock.Move("Qiu", "yard", "relative");
        clock.Tomorrow();
        Check(ask.State == PromiseState.Overdue && clock.Step("Lin", hall).Work == null, "permission blocked");
        lin.Work.Permit("stove");
        Check(clock.Step("Lin", hall).Work.Method == "bank" && ask.State == PromiseState.Late
            && clock.Feedback("Qiu", "Lin") == PromiseState.Overdue, "late unseen repair");
        clock.Move("Qiu", "hall", "relative");
        var next = new PracticeWorld("hall", "chill");
        Check(clock.Ask("before", next, "Qiu", "Lin", "warm", clock.Now + 10) == null,
            "unconfirmed old promise blocks another request");
        Check(clock.Inspect("night", "Qiu") && clock.Feedback("Qiu", "Lin") == PromiseState.Late
            && ask.KnownBy("Wu") == PromiseState.None, "evidence stays local");
        Check(lin.Work.Notice(hall).Count == 0, "closed");
        var renewal = clock.Ask("after", next, "Qiu", "Lin", "warm", clock.Now + 10);
        Check(renewal?.Reply == Answer.Accepted && renewal.State == PromiseState.Open,
            "inspection allows a new agreement but cannot complete it");
        next.Tool("flint");
        next.Tool("coal");
        clock.Move("Qiu", "yard", "relative");
        lin.Window("warm", clock.Now + 10);
        clock.Step("Lin", next);
        clock.Step("Lin", next);
        clock.Elapse(5);
        Check(renewal.State == PromiseState.Kept && renewal.KnownBy("Qiu") == PromiseState.Overdue,
            "on-time result unseen by absent requester");
        clock.Move("Qiu", "hall", "relative");
        Check(clock.Inspect("after", "Qiu") && clock.Feedback("Qiu", "Lin") == PromiseState.Kept,
            "later inspection confirms timely performance");
        Console.WriteLine($"night day={clock.Day} minute={clock.Now} first={ask.State} renewal={renewal.State} observed={clock.Feedback("Qiu","Lin")}");
    }

    static void Drainage()
    {
        var time = new AgencyDay();
        var keeper = time.Join("Lin", "gardener", "hill");
        keeper.Work.Care("ponding", "drained");
        keeper.Work.Learn("ditch", "ponding", "drained", "spade", 6);
        keeper.Work.Learn("bail", "ponding", "drained", "bucket", 4);
        string Habit(string place = "hill") => keeper.Habits.Recall("ponding", "drained", "gardener", place);
        Turn Rain(string source, string method, bool ordered = false, bool broken = false)
        {
            var site = new PracticeWorld("hill");
            site.Set("ponding", true, source);
            site.Tool("spade", !broken);
            site.Tool("bucket");
            var turn = time.Step("Lin", site, method, ordered);
            Check(turn.Work != null && site.Has("drained") == turn.Work.Success, "physical drainage");
            return turn;
        }
        Rain("one", "ditch");
        Rain("two", "ditch");
        time.Tomorrow();
        Rain("one", "ditch");
        Rain("three", "ditch", true);
        Check(Habit() == null, "same day, replay or command");
        Rain("four", "ditch");
        Check(Habit() == "ditch" && Habit("marsh") == null, "place bound");
        time.Tomorrow();
        Check(Rain("five", "").Habitual, "habit applied in actual choice");
        for (int i = 0; i < 2; i++)
        {
            var onlyBucket = new PracticeWorld("hill", "ponding");
            onlyBucket.Tool("bucket");
            Check(time.Step("Lin", onlyBucket).Work.Method == "bail", "forced alternative");
            time.Tomorrow();
        }
        Check(Habit() == "ditch", "no opportunity to use the old technique");
        Rain("six", "bail");
        Check(Habit() == "ditch", "one departure");
        time.Tomorrow();
        Rain("seven", "bail");
        Check(Habit() == "bail", "active replacement");
        Console.WriteLine($"drainage day={time.Day} opening={Habit()}");
    }

    static void Signal()
    {
        var time = new AgencyDay();
        var watch = time.Join("Xu", "watch", "wall");
        watch.Work.Care("fog", "warned");
        watch.Work.Care("dark", "lit");
        watch.Work.Learn("beat", "fog", "warned", "drum", 3);
        watch.Work.Learn("raise", "dark", "lit", "lantern", 2);
        var wall = new PracticeWorld("wall", "dark", "fog");
        wall.Tool("drum");
        wall.Tool("lantern");
        watch.Window("lit", 2);
        watch.Window("warned", 5);
        Check(time.Step("Xu", wall).Work.Method == "raise" && time.Step("Xu", wall).Work.Method == "beat"
            && time.Now == 5, "unique joint window");
        Console.WriteLine("wall lantern + drum by minute 5");
    }

    static void Shelter()
    {
        var time = new AgencyDay();
        var roofer = time.Join("Ye", "roofer", "school");
        roofer.Work.Care("leak", "dry");
        roofer.Work.Learn("lash", "leak", "frame", "rope", 3);
        roofer.Work.Learn("cover", "frame", "dry", "cloth", 2);
        var roof = new PracticeWorld("school", "leak");
        roof.Tool("rope", singleUse: true);
        roof.Tool("cloth");
        Check(time.Step("Ye", roof).Work.Method == "lash", "begin cover");
        roof.RemoveTool("cloth");
        Check(time.Step("Ye", roof).Work == null && roof.Has("frame"), "lost material");
        roofer.Work.Learn("thatch", "frame", "dry", "reed", 6);
        roof.Tool("reed");
        Check(time.Step("Ye", roof).Work.Method == "thatch" && roof.Has("dry") && time.Now == 10, "new means");
        Console.WriteLine("school frame retained, thatch substituted");
    }
}
