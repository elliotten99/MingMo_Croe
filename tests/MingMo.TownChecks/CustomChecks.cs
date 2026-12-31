using System;
using System.Linq;
using MingMo.People.Agency.Living;

static class CustomChecks
{
    public static void Run(Action<bool, string> check)
    {
        var c = new Customs();
        bool Has(string method = "press", string role = "keeper", long place = 1) =>
            c.Recall("leak", "retain", role, place).Contains(method);
        void Good(long source, long day, string role = "keeper", long place = 1) =>
            c.Record(source, day, "leak", "retain", role, place, "press", true);
        void Change(long source, long day, string method) =>
            c.Record(source, day, "leak", "retain", "keeper", 1, method, true, deliberate: true);

        Good(1, 0);
        Good(2, 0);
        Good(1, 1);
        check(!Has(), "One day or a replay cannot establish a custom");
        c.Record(3, 1, "leak", "retain", "keeper", 1, "press", null);
        c.Record(4, 1, "leak", "retain", "keeper", 1, "press", true, autonomous: false);
        c.Record(5, 1, "leak", "retain", "keeper", 1, "press", true, blocked: true);
        c.Record(6, 1, "leak", "retain", "keeper", 1, "press", true, present: false);
        c.Record(7, 1, "leak", "retain", "keeper", 1, "press", true, automatic: true);
        Good(4, 2);
        check(!Has(), "No borrowed, blocked, commanded, unseen or automatic proof");
        Good(8, 2);
        check(Has() && !Has(place: 2) && !Has(role: "guest"), "Direct learning stays local");
        check(!c.Recall("spill", "retain", "keeper", 1).Any() &&
            !c.Recall("leak", "empty", "keeper", 1).Any(), "Trigger and purpose matter");
        Good(9, 3, "guest", 2);
        check(!Has(place: 3) && !Has(role: "visitor"), "Two varying factors do not isolate a cause");
        Good(10, 4, place: 2);
        check(Has(place: 3) && Has(role: "visitor", place: 2) && !Has(role: "visitor", place: 3),
            "Only directly supported one-factor transfer");
        c.Record(11, 5, "leak", "retain", "keeper", 3, "press", false, automatic: true);
        check(!Has(place: 3) && Has(place: 4) && Has(), "A discovered failure is local");
        c.Record(12, 6, "leak", "retain", "keeper", 1, "press", false, blocked: true);
        check(Has(), "A blocked attempt is no counterexample");
        Change(13, 7, "bind");
        Change(14, 7, "bind");
        check(Has() && !Has("bind"), "One day's deliberate switch is insufficient");
        Change(15, 8, "bind");
        check(!Has() && Has("bind"), "Second independent switch suspends the old opening");
        Change(16, 9, "press");
        check(!Has() && Has("bind"), "First fresh success cannot restore a dormant opening");
        Change(17, 10, "press");
        check(Has() && !Has("bind"), "Two fresh days recover it");
        c.Record(18, 11, "leak", "retain", "keeper", 2, "press", false);
        check(!Has(place: 2) && Has(place: 4), "One exception cannot erase other places' earlier contrast");
        check(!new Customs().Recall("leak", "retain", "keeper", 1).Any(), "Evidence belongs to one actor");
    }
}
