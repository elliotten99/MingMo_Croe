using System;
using System.Collections.Generic;
using MingMo.Core.People.Agency;

static class ConversationChecks
{
    static void Expect(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    public static void Run()
    {
        var day = new AgencyDay();
        var talk = new Conversation(day);
        var site = new PracticeWorld("hall", "dark");
        day.Join("host", "owner", "hall").Work.Care("dark", "lit");
        var guest = day.Join("guest", "visitor", "hall");
        day.Join("near", "visitor", "hall");
        day.Join("far", "visitor", "lane");
        day.Join("child", "visitor", "hall");
        talk.Word("dark", "屋里黑了");
        talk.Word("lit", "点灯");
        talk.Word("strike", "打火");
        Expect(talk.Ask("a", site, "host", "guest", "lit", 20).Reason == "unwilling", "personal concern");
        talk.Care("guest", "lit");
        Expect(talk.Ask("b", site, "host", "guest", "lit", 20).Reason == "no_method", "no means");
        guest.Work.Learn("strike", "dark", "lit", "flint", 2);
        site.Tool("flint");
        Expect(talk.Ask("c", site, "host", "guest", "lit", 20, availableAt: 19).Reason == "too_late",
            "being occupied prevents an answer of yes");
        var sound = new Dictionary<string, Hearing> {
            ["host"] = Hearing.Partial, ["far"] = Hearing.Clear, ["child"] = Hearing.Missed
        };
        int start = day.Now;
        var exchange = talk.Ask("d", site, "host", "guest", "lit", 20, replies: sound, spendMinute: false);
        sound["host"] = Hearing.Clear;
        Expect(day.Now == start && exchange.Opening.Contains("点灯") && exchange.Response.Contains("打火")
            && exchange.Request.State == PromiseState.Open && !site.Has("lit"), "host owns time and work");
        Expect(exchange.HeardReply("near") == exchange.Response && exchange.HeardReply("far") == ""
            && exchange.HeardReply("child") == "" && exchange.HeardReply("host").Length > 0
            && !exchange.HeardReply("host").Contains("打火") && exchange.Request.KnownBy("host") == PromiseState.None,
            "one reply, independent memories");
        var replay = talk.Ask("d", site, "host", "guest", "lit", 20, replies: sound, spendMinute: false);
        Expect(replay.Request == exchange.Request && replay.Reason == exchange.Reason
            && replay.Response == exchange.Response && replay.HeardReply("host") == exchange.HeardReply("host")
            && day.Now == start, "same utterance keeps the original reply and hearing");
        day.Elapse(1);
        Expect(day.Step("guest", site).Work.Complete && exchange.Request.KnownBy("near") == PromiseState.Kept
            && exchange.Request.KnownBy("child") == PromiseState.None, "knowledge follows verified work");
        Console.WriteLine("PASS local conversation");
    }
}
