using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.People.Agency.Living;

static class AffordanceChecks
{
    public static void Run(Action<bool, string> check)
    {
        var width = new Measure("edge", "width", "mm");
        var depth = new Measure("edge", "thickness", "mm");
        var span = new Measure("hole", "span", "mm");
        var gap = new Measure("slot", "gap", "mm");
        var fold = new Affordance(1, "double", 7)
            .Slot("layer").Slot("support").Contact("layer", "support")
            .Require("layer", depth, 1).Scale("layer", width, 1, 2).Scale("layer", depth, 2, 1)
            .Fit("layer", width, "support", span, true).Fit("layer", depth, "support", gap, false);
        var pair = new Dictionary<string, long> { ["layer"] = 9, ["support"] = 11 };
        AffordanceView View(long mm, long thickness = 1)
        {
            var view = new AffordanceView();
            view.See(9, width, mm);
            view.See(9, depth, thickness);
            view.See(11, span, 28);
            view.See(11, gap, 3);
            view.Touch(11, 9, true);
            return view;
        }
        var own = View(64);
        var choice = fold.Expand(own, objects => objects["layer"] * 100 + objects["support"]).Single();
        check(choice.Step.Id == 911 && choice.Step.Seconds == 7 &&
            choice.Step.Changes.Single(c => c.Property == width.Key).Delta == -32 &&
            choice.Step.Changes.Single(c => c.Property == depth.Key).Delta == 1,
            "The two resulting dimensions must fit at the same time");
        check(fold.Verify(View(48), choice).Status == FitStatus.Incompatible &&
            !fold.Expand(View(48), objects => 2).Any(), "Hidden difference versus known poor fit");
        check(fold.Verify(View(64, 2), choice).Status == FitStatus.Incompatible &&
            fold.Verify(View(56), choice).Step.Changes.Single(c => c.Property == width.Key).Delta == -28,
            "Recheck actual thickness and recompute the exact boundary width");
        check(fold.Bind(View(63), 9, pair).Status == FitStatus.Incompatible,
            "Never silently truncate a fractional millimeter");
        var methods = new Methods();
        methods.See(9, width.Key, 64);
        methods.See(9, depth.Key, 1);
        methods.See(11, span.Key, 28);
        methods.See(11, gap.Key, 3);
        methods.Value("fit");
        methods.Experience("fit", depth.Key, 2);
        methods.Learn(choice.Step);
        check(methods.Plans(methods.Concerns().Single(), 7).Single().First.Id == 911,
            "Expanded operation enters the person's existing planning path");

        var liquid = new Measure("inside", "water", "ml");
        var transfer = new Affordance(2, "decant", 3).Slot("from").Slot("into")
            .Contact("from", "into").Require("into", liquid, 0, 5)
            .Change("from", liquid, -5).Change("into", liquid, 5);
        var vessels = new AffordanceView();
        vessels.See(1, liquid, 5);
        vessels.See(2, liquid, 2);
        var endpoints = new Dictionary<string, long> { ["from"] = 1, ["into"] = 2 };
        check(transfer.Bind(vessels, 12, endpoints).Status == FitStatus.Unknown,
            "An unobserved contact is not known absence");
        vessels.Touch(1, 2, true);
        var pour = transfer.Bind(vessels, 12, endpoints);
        check(pour.Status == FitStatus.Ready && pour.Step.Changes.Sum(c => c.Delta) == 0,
            "A local transfer consumes and adds equal amounts");
        vessels.Touch(1, 2, false);
        check(transfer.Verify(vessels, pour).Status == FitStatus.Incompatible,
            "Broken contact during execution invalidates an earlier belief");
        endpoints["into"] = 1;
        check(transfer.Bind(vessels, 12, endpoints).Status == FitStatus.Incompatible,
            "Distinct participants by default");

        var baseAngle = new Measure("base", "angle", "mrad");
        var tipAngle = new Measure("tip", "angle", "mrad");
        var hinge = new Affordance(3, "rotate", 3).Slot("base").Slot("arm").AllowSame("base", "arm")
            .Require("base", baseAngle, 0, 0).Change("arm", tipAngle, 90);
        var angles = new AffordanceView();
        var same = new Dictionary<string, long> { ["base"] = 5, ["arm"] = 5 };
        angles.See(5, baseAngle, 0);
        angles.See(5, new Measure("tip", "angle", "rad"), 0);
        check(hinge.Bind(angles, 17, same).Status == FitStatus.Unknown,
            "Neither another part nor another unit supplies this observation");
        angles.See(5, tipAngle, 0);
        check(hinge.Bind(angles, 17, same).Step.Changes.Single().Property == tipAngle.Key,
            "Two parts of the same participant when expressly allowed");
        var impossible = new Affordance(4, "contradiction", 4).Slot("base").Slot("arm")
            .AllowSame("base", "arm").Require("base", baseAngle, 0, 0)
            .Require("arm", baseAngle, 1).Change("arm", tipAngle, 90);
        check(impossible.Bind(new AffordanceView(), 18, same).Status == FitStatus.Incompatible,
            "Contradiction caused by aliasing needs no hidden observation");
        bool conflict = false;
        try { new Affordance(5, "invalid", 1).Slot("p").Require("p", depth, 2).Require("p", depth, 0, 1); }
        catch (ArgumentException) { conflict = true; }
        check(conflict, "Disjoint preconditions rejected at construction");
    }
}
