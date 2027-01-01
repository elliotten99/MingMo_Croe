using System;
using System.Linq;
using MingMo.Core.People.Agency;

static class ObjectsChecks
{
    static void Check(bool pass, string why)
    {
        if (!pass) throw new InvalidOperationException(why);
    }

    static Practice Cleaner()
    {
        var p = new Practice("清") { Place = "堂" };
        p.Care("洒水", "地干");
        p.Learn("吸水", "洒水", "湿布", "吸水物", 2);
        p.Learn("拧入盆", "湿布", "地干", "容器", 3);
        return p;
    }

    static void Equivalent(int n, bool reverse)
    {
        var p = Cleaner();
        var site = new PracticeWorld("堂", "洒水");
        for (int i = 0; i < n; i++)
        {
            int id = reverse ? n - i - 1 : i;
            site.Put("布" + id, "吸水物", usesLeft: 1);
            site.Put("盆" + id, "容器", usesLeft: 1);
        }
        var need = p.Notice(site).Single();
        var plan = p.Plan(site, need);
        Check(site.Groups(p, "吸水物").Single().Count == n &&
            site.Groups(p, "容器").Single().Count == n &&
            plan?.Method == "吸水" && plan.Minutes == 5 && !plan.UsedPreference,
            "equivalent objects must not multiply the route");
        site.Occupy("布0", true);
        var first = site.Try(p, plan);
        Check(first.Success && !first.Complete && first.ObjectId == "布1" &&
            site.Remaining("布0") == 1 && site.Remaining("布1") == 0, "bind after selecting method");
        var last = site.Try(p, p.Plan(site, need));
        Check(last.Complete && last.ObjectId == "盆0" && site.Remaining("盆0") == 0 &&
            site.Has("地干") && first.Minutes + last.Minutes == 5, "one actual item per step");
    }

    static void RightsAndWear()
    {
        var p = Cleaner();
        var site = new PracticeWorld("堂", "洒水");
        site.Tool("容器");
        site.Put("甲", "吸水物", "借用", usesLeft: 2);
        site.Put("乙", "吸水物", occupied: true, usesLeft: 2);
        site.Put("丙", "吸水物", usesLeft: 2);
        site.Put("丁", "吸水物", usesLeft: 1);
        var need = p.Notice(site).Single();
        Check(site.Groups(p, "吸水物").Count == 4 && p.Plan(site, need) == null,
            "different wear cannot be settled by iteration");
        site.Occupy("丁", true);
        var planned = p.Plan(site, need);
        site.Occupy("丙", true);
        p.Permit("借用");
        var stopped = site.Try(p, planned);
        Check(!stopped.Success && stopped.Minutes == 0 && stopped.ObjectId == "" &&
            site.Remaining("甲") == 2, "no silent transfer to borrowed item");
        site.Occupy("乙", false);
        Check(p.Plan(site, need) == null, "permission to borrow does not erase title differences");
        site.Occupy("乙", true);
        planned = p.Plan(site, need);
        p.Revoke("借用");
        Check(!site.Try(p, planned).Success && !site.Has("湿布"), "permission changed after planning");
    }

    static void HiddenDefect()
    {
        var p = Cleaner();
        var site = new PracticeWorld("堂", "洒水");
        site.Tool("容器");
        site.Put("A", "吸水物", usesLeft: 2, sound: false);
        site.Put("B", "吸水物", usesLeft: 2);
        var need = p.Notice(site).Single();
        var plan = p.Plan(site, need);
        var lost = site.Try(p, plan);
        Check(!lost.Success && lost.Minutes == 2 && site.Remaining("A") == 1 &&
            !site.Has("湿布") && site.Try(p, plan).Minutes == 0, "failed trial cost and replay");
        Check(site.Groups(p, "吸水物").Single(g => g.KnownBroken).Count == 1 &&
            site.Try(p, p.Plan(site, need)).ObjectId == "B", "only the failed item is ruled out");
    }

    static void SharedSupply()
    {
        var p = new Practice("守") { Place = "坊" };
        p.Care("漏雨", "堵漏");
        p.Learn("堵缝", "漏雨", "封缝", "泥", 2);
        p.Learn("加固", "封缝", "堵漏", "泥", 4);
        var site = new PracticeWorld("坊", "漏雨");
        site.Put("泥1", "泥", usesLeft: 1);
        var need = p.Notice(site).Single();
        Check(p.Plan(site, need) == null, "cannot spend one piece twice");
        site.Put("泥2", "泥", usesLeft: 1);
        Check(site.Try(p, p.Plan(site, need)).Success, "two pieces suffice");
        var next = p.Plan(site, need);
        site.Occupy("泥2", true);
        Check(!site.Try(p, next).Success && site.Has("封缝") && !site.Has("堵漏") &&
            site.Remaining("泥1") == 0, "later contention preserves earlier work");
    }

    public static void Run()
    {
        foreach (int n in new[] { 2, 4, 8 })
            foreach (bool reverse in new[] { false, true }) Equivalent(n, reverse);
        RightsAndWear();
        HiddenDefect();
        SharedSupply();
    }
}
