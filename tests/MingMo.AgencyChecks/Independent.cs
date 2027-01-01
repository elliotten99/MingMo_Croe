using System;
using System.Collections.Generic;
using MingMo.Core.People.Agency;

static class Independent
{
    static void Require(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }

    public static void Run()
    {
        var errors = new List<string>();
        void Check(string label, Action test)
        {
            try { test(); }
            catch (Exception e) { errors.Add(label + " — " + e.Message); }
        }
        foreach (bool reverse in new[] { false, true })
        {
            Check("window " + reverse, () => Windows(reverse));
            Check("conflict " + reverse, () => Windows(reverse, true));
        }
        Check("local promise", LocalPromise);
        Check("positive evidence", () => Evidence(false, false, false));
        Check("same day", () => Evidence(true, false, false));
        Check("same incident", () => Evidence(false, true, false));
        Check("command", () => Evidence(false, false, true));
        Check("shared incident", SharedIncident);
        Check("failed finish", FailedFinish);
        if (errors.Count != 0) throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
    }

    static void Windows(bool reverse, bool clash = false)
    {
        var host = new AgencyDay();
        var p = host.Join("weaver", "owner", "shop");
        var site = new PracticeWorld("shop", "rip", "cold");
        if (reverse) p.Work.Care("cold", "warm");
        p.Work.Care("rip", "mended");
        if (!reverse) p.Work.Care("cold", "warm");
        p.Work.Learn("sew", "rip", "mended", "needle", 8);
        p.Work.Learn("light", "cold", "warm", "stove", 2);
        site.Tool("needle");
        site.Tool("stove");
        p.Window("mended", 8);
        p.Window("warm", clash ? 9 : 10);
        var first = host.Step("weaver", site);
        if (clash)
        {
            Require(first.Work == null && host.Now == 1 && !site.Has("warm") && !site.Has("mended"),
                "neither loss was accepted");
            return;
        }
        Require(first.Work?.Method == "sew" && host.Now == 8 && site.Has("mended"), "longer job must go first");
        Require(host.Step("weaver", site).Work?.Complete == true && site.Has("warm") && host.Now == 10,
            "second task fits exactly");
    }

    static void LocalPromise()
    {
        var host = new AgencyDay();
        host.Join("owner", "owner", "shop").Work.Care("rip", "mended");
        var helper = host.Join("helper", "visitor", "shop");
        helper.Work.Learn("sew", "rip", "mended", "needle", 3);
        host.Join("neighbor", "visitor", "gate");
        host.Willing("helper", "mended");
        var site = new PracticeWorld("shop", "rip");
        site.Tool("needle", false);
        host.Elapse(1438);
        var request = host.Ask("one", site, "owner", "helper", "mended", 1442);
        host.Move("neighbor", "shop", "visitor");
        host.Move("owner", "gate", "owner");
        Require(request?.Reply == Answer.Accepted && request.HeardBy("neighbor") == Hearing.Missed,
            "late arrival cannot hear earlier words");
        Require(host.Step("helper", site).Work?.Success == false && host.Now == 1442 &&
            !site.Has("mended") && request.State == PromiseState.Open, "broken needle must cost time only");
        site.Tool("needle");
        Require(host.Step("helper", site).Work?.Complete == true && request.State == PromiseState.Late &&
            host.Feedback("owner", "helper") == PromiseState.Overdue && !host.Inspect("one", "owner"),
            "completion must not travel to the gate");
        host.Move("owner", "shop", "owner");
        Require(host.Inspect("one", "owner") && host.Feedback("owner", "helper") == PromiseState.Late,
            "inspection did not update old promise");
    }

    static Resident Join(AgencyDay host)
    {
        var p = host.Join("keeper", "tenant", "barn");
        p.Work.Care("rain", "dry");
        p.Work.Learn("hoist", "rain", "raised", "rope", 4);
        p.Work.Learn("tie", "raised", "dry", "peg", 3);
        p.Work.Learn("cover", "rain", "dry", "sheet", 2);
        return p;
    }

    static PracticeWorld Site(string place, string incident, bool sound = true)
    {
        var site = new PracticeWorld(place);
        site.Set("rain", true, incident);
        site.Tool("rope");
        site.Tool("peg", sound);
        return site;
    }

    static void Train(AgencyDay host, PracticeWorld site, bool commanded = false)
    {
        var start = host.Now;
        var first = host.Step("keeper", site, commanded: commanded);
        Require(first.Work?.Method == "hoist" && site.Has("raised") && !site.Has("dry"), "bad intermediate");
        Require(host.Step("keeper", site).Work?.Complete == true && site.Has("dry") && host.Now == start + 7,
            "missing verified finish");
    }

    static void Evidence(bool sameDay, bool sameSource, bool command)
    {
        var host = new AgencyDay();
        var p = Join(host);
        Train(host, Site("barn", "storm1"));
        if (!sameDay) host.Tomorrow();
        Train(host, Site("barn", sameSource ? "storm1" : "storm2"), command);
        host.Tomorrow();
        var probe = Site("barn", "storm3");
        probe.Tool("sheet");
        host.Move("keeper", "gate", "tenant");
        Require(host.Step("keeper", probe).Work == null, "remote work");
        host.Move("keeper", "barn", "tenant");
        Require(p.Habits.Recall("rain", "dry", "guest", "barn") == null &&
            p.Habits.Recall("rain", "dry", "tenant", "dock") == null &&
            p.Habits.Recall("rain", "warm", "tenant", "barn") == null &&
            p.Habits.Recall("snow", "dry", "tenant", "barn") == null, "unsupported transfer");
        var turn = host.Step("keeper", probe);
        if (sameDay || sameSource || command)
            Require(!turn.Habitual && turn.Work == null, "unearned preference");
        else Require(turn.Habitual && turn.Work?.Method == "hoist", "missing learned choice");
    }

    static void SharedIncident()
    {
        var host = new AgencyDay();
        var p = Join(host);
        foreach (string storm in new[] { "squall", "shower" })
        {
            host.Move("keeper", "barn", "tenant");
            var barn = Site("barn", storm);
            Require(host.Step("keeper", barn).Work?.Method == "hoist" && !barn.Has("dry"), "barn setup");
            host.Move("keeper", "dock", "tenant");
            var dock = new PracticeWorld("dock");
            dock.Set("rain", true, storm);
            dock.Tool("sheet");
            Require(host.Step("keeper", dock).Work?.Method == "cover" && dock.Has("dry"), "dock setup");
            host.Tomorrow();
        }
        Require(p.Habits.Recall("rain", "dry", "tenant", "dock") != "hoist",
            "dock learned barn's uncompleted opening despite having no rope on either day");
    }

    static void FailedFinish()
    {
        var host = new AgencyDay();
        var p = Join(host);
        foreach (string place in new[] { "barn", "dock" })
        {
            host.Move("keeper", place, "tenant");
            Train(host, Site(place, place + "1"));
            host.Tomorrow();
            Train(host, Site(place, place + "2"));
            host.Tomorrow();
        }
        var bad = Site("dock", "storm5", false);
        bad.Tool("sheet");
        Require(host.Step("keeper", bad).Habitual, "missing established opening");
        bad.RemoveTool("sheet");
        Require(host.Step("keeper", bad).Work?.Success == false && !bad.Has("dry"), "peg did not fail");
        bad.Tool("sheet");
        Require(host.Step("keeper", bad).Work?.Method == "cover" && bad.Has("dry"), "no local fallback");
        Require(p.Habits.Recall("rain", "dry", "tenant", "barn") == "hoist", "failure leaked to barn");
        Require(p.Habits.Recall("rain", "dry", "tenant", "dock") != "hoist",
            "failed habitual route still preferred at the dock after changing method");
    }
}
