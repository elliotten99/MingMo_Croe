using System;
using MingMo.Core.People.Agency;

static class FollowUp
{
    static void Expect(bool valid, string reason)
    {
        if (!valid) throw new Exception(reason);
    }

    public static void Run()
    {
        KeepPages();
        LoseBoth();
        Replies();
        Replan(false);
        Replan(true);
        Contrast();
        Console.WriteLine("PASS later controls: separate outcomes, hesitation, replies, continuation, substitution, transfer");
    }

    static void KeepPages()
    {
        var day = new AgencyDay();
        var reader = day.Join("reader", "scribe", "study");
        day.Join("friend", "walker", "study").Work.Care("departure", "ready");
        day.Willing("reader", "ready");
        reader.Work.Care("gust", "safe");
        reader.Work.Learn("press", "gust", "safe", "stone", 4);
        reader.Work.Learn("pack", "departure", "ready", "bag", 3);
        reader.AcceptException("ready", "safe", Deliberation.Missed, "rain");
        for (int i = 0; i < 2; i++)
        {
            var room = new PracticeWorld("study", "departure", "gust", "rain");
            room.Tool("stone");
            room.Tool("bag");
            var promise = day.Ask("walk" + i, room, "friend", "reader", "ready", day.Now + 4);
            reader.Window("safe", day.Now + 4);
            Expect(day.Step("reader", room).Decision.Reason == "accepted_loss" && room.Has("safe")
                && promise.State == PromiseState.Overdue, "protecting pages costs the appointment");
            Expect(day.Step("reader", room).Work.Complete && promise.State == PromiseState.Late, "late packing");
            day.Tomorrow();
        }
        var other = new PracticeWorld("study", "gust", "departure");
        other.Tool("bag");
        reader.Window("safe", day.Now + 10);
        var kept = day.Ask("third", other, "friend", "reader", "ready", day.Now + 4);
        Expect(day.Step("reader", other).Work.Method == "pack" && kept.State == PromiseState.Kept,
            "on-time performance");
        Expect(day.Step("reader", other).Work == null, "no means");
        day.Tomorrow();
        reader.Work.Learn("fold", "gust", "safe", "case", 3);
        var later = new PracticeWorld("study", "gust", "departure");
        later.Tool("stone");
        later.Tool("case");
        later.Tool("bag");
        reader.Window("safe", day.Now + 8);
        var again = day.Ask("fourth", later, "friend", "reader", "ready", day.Now + 4);
        Expect(day.Step("reader", later).Work.Method == "pack" && again.State == PromiseState.Kept,
            "keep the new promise first");
        var resumed = day.Step("reader", later);
        Expect(resumed.Habitual && resumed.Work.Method == "press" && later.Has("safe"),
            "same person uses learned technique after keeping promise");
        Console.WriteLine($"study day={day.Day} promise={again.State} learned={resumed.Work.Method}");
        Expect(reader.Habits.Recall("gust", "safe", "scribe", "study") == "press", "independent habit");
    }

    static void LoseBoth()
    {
        var day = new AgencyDay();
        var p = day.Join("watch", "keeper", "tower");
        var site = new PracticeWorld("tower", "dusk", "fog");
        p.Work.Care("dusk", "lit");
        p.Work.Care("fog", "heard");
        p.Work.Learn("light", "dusk", "lit", "wick", 2);
        p.Work.Learn("call", "fog", "heard", "bell", 2);
        site.Tool("wick");
        site.Tool("bell");
        p.Window("lit", 5);
        p.Window("heard", 5);
        foreach (string why in new[] { "undetermined_order", "undetermined_order", "unresolved_objections",
            "unresolved_objections", "no_open_window", "no_open_window" })
            Expect(day.Step("watch", site).Decision.Reason == why, "time changed the options");
        Expect(day.Now == 6 && !site.Has("lit") && !site.Has("heard"), "lost both windows");
    }

    static void Replies()
    {
        var day = new AgencyDay();
        day.Join("elder", "host", "hall").Work.Care("dark", "light");
        day.Join("child", "guest", "hall").Work.Learn("strike", "dark", "light", "flint", 2);
        day.Join("other", "guest", "hall");
        day.Willing("child", "light");
        var site = new PracticeWorld("hall", "dark");
        site.Tool("flint");
        var declined = day.Ask("wait", site, "elder", "child", "light", 10, condition: "clear");
        Expect(!declined.ConditionMet && declined.ReplyHeardBy("elder") == Answer.Declined, "unmet condition");
        site.Set("clear", true);
        var quiet = day.Ask("quiet", site, "elder", "child", "light", 10, respond: false);
        Expect(quiet.HeardBy("child") == Hearing.Clear && quiet.Reply == Answer.None, "silence");
        day.Move("elder", "hall", "host", listening: false);
        var reply = day.Ask("again", site, "elder", "child", "light", 10, condition: "clear");
        Expect(reply.ConditionMet && reply.Reply == Answer.Accepted && reply.ReplyHeardBy("elder") == Answer.None
            && reply.ReplyHeardBy("other") == Answer.Accepted && reply.KnownBy("elder") == PromiseState.None
            && !site.Has("light"), "a spoken answer can go unheard");
        Expect(day.Step("child", site).Work.Complete && reply.State == PromiseState.Kept, "performance");
    }

    static void Replan(bool abandon)
    {
        var day = new AgencyDay();
        var p = day.Join("m", "maker", "shed");
        p.Work.Care("wind", "braced");
        p.Work.Learn("dig", "wind", "hole", "pick", 2);
        p.Work.Learn("stake", "hole", "braced", "pole", 2);
        p.Work.Learn("weight", "wind", "braced", "rock", 2);
        for (int i = 0; i < 3; i++)
        {
            var site = new PracticeWorld("shed", "wind");
            site.Tool("pick");
            site.Tool("pole");
            if (i == 2) site.Tool("rock");
            var first = day.Step("m", site);
            if (i == 2)
                Expect(first.Habitual && first.Work.Method == (abandon ? "weight" : "dig"),
                    "check the learned opening before changing tools");
            if (abandon)
            {
                site.RemoveTool("pole");
                site.Tool("rock");
            }
            var last = site.Has("braced") ? first : day.Step("m", site);
            Expect(last.Work?.Method == (abandon ? "weight" : "stake") && site.Has("braced"),
                "only a causal opening is learned");
            day.Tomorrow();
        }
    }

    static void Contrast()
    {
        var day = new AgencyDay();
        var p = day.Join("Yu", "guide", "south");
        p.Work.Care("mist", "signal");
        p.Work.Learn("ring", "mist", "signal", "bell", 2);
        p.Work.Learn("wave", "mist", "signal", "flag", 2);
        foreach (string place in new[] { "south", "north", "west", "west" })
        {
            day.Move("Yu", place, "guide");
            var site = new PracticeWorld(place, "mist");
            site.Tool("bell");
            if (place == "west") site.Tool("flag");
            Expect(day.Step("Yu", site).Habitual == (place == "west"), "transfer needs a contrast");
            day.Tomorrow();
        }
        Expect(p.Habits.Recall("mist", "signal", "guest", "west") == null, "role still matters");
        day.Move("Yu", "west", "guide");
        var different = new PracticeWorld("west", "mist");
        different.Tool("flag");
        day.Step("Yu", different);
        Expect(p.Habits.Recall("mist", "signal", "guide", "west") == null, "automatic use did not entrench");
    }
}
