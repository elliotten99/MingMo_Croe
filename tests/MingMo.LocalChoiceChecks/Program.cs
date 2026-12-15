using System.Reflection;
using MingMo.Core;

var select = typeof(Record).Assembly.GetType("MingMo.Core.Continuity.LocalChoice", true)!
    .GetMethod("Select", BindingFlags.NonPublic | BindingFlags.Static)!
    .CreateDelegate<Func<Record, int, string, string, IEnumerable<Record>, Record>>();

static void Check(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException(name);
    Console.WriteLine("PASS " + name);
}

static Record Person(string id) => new Record {
    Text = { ["id"] = id },
    Numbers = { ["hours"] = 6, ["skill"] = 3, ["stamina"] = 5, ["risk"] = 1 }
};

static Record Offer(string id, long value, string place = "home") => new Record {
    Text = { ["id"] = id, ["action"] = "work", ["target"] = "desk", ["place"] = place },
    Numbers = { ["benefit"] = value, ["hours"] = 6, ["skill"] = 3, ["stamina"] = 5 }
};

Record Choose(Record actor, params Record[] offers) => select(actor, 12, "home", "support", offers);
var a = Person("a");
var b = Person("b");
var x = Offer("review", 30, "town");
x.Text["permit"] = "writ";
a.Text["permit"] = "writ";
a.Numbers["permit_from"] = 12;
a.Numbers["permit_through"] = 12;
var approved = Choose(a, x);
Check(approved.S("actor") == "a" && approved.S("action") == "work" &&
      approved.S("choice") == "review" && approved.N("score") == 30 &&
      approved.S("intent").StartsWith("person-intent/", StringComparison.Ordinal) &&
      approved.Refs.SequenceEqual(new[] { "writ" }), "same-day mandate and proposal basis");
Check(Choose(b, x).S("reason:review") == "permission_unavailable" &&
      select(a, 11, "home", "support", new[] { x }).S("action") == "" &&
      select(a, 13, "home", "support", new[] { x }).S("action") == "",
      "another official, future and expired mandate");
var other = Offer("transfer", 60);
other.Text["permit"] = "writ";
other.Text["target"] = "other";
Check(Choose(a, x, other).S("reason") == "no_feasible_opportunity", "ambiguous mandate cannot expand its scope");
a.Text["permit_action"] = "work";
a.Text["permit_target"] = "desk";
Check(Choose(a, x, other).S("choice") == "review" && Choose(a, other).S("reason:transfer") == "permission_unavailable",
      "explicit office target remains binding even without the original offer");
a.Numbers["permit_from"] = (1L << 32) + 12;
Check(Choose(a, x).S("action") == "", "an overflowing start date cannot create a permit");
a.Numbers["permit_from"] = 12;

var care = Offer("tend", 4);
care.Numbers["meets_duty"] = 1;
a.Numbers["stay_home"] = 1;
a.Text["duty"] = "";
var stuck = Choose(a, care, x);
Check(stuck.S("choice") == "tend" && stuck.S("reason:review") == "household_duty_at_home", "binding household duty");
a.Numbers["stay_home"] = 0;
a.Numbers["care"] = 28;
x.Numbers["meets_duty"] = 1;
a.Text["duty"] = "care-order";
var helping = Choose(a, x, care);
Check(helping.S("choice") == "tend" && helping.N("score") == 32 && helping.N("score:review") == 30 &&
      helping.Refs.SequenceEqual(new[] { "care-order" }),
      "voluntary care is valuable only at home");
a.Numbers["care"] = 0;
Check(Choose(a, x, care).S("choice") == "review", "released care priority restores the alternative");
foreach (var key in new[] { "skill", "hours", "stamina" })
{
    var limit = Offer(key, 50);
    limit.Numbers[key]++;
    Check(Choose(a, limit).S("reason:" + key) == (key == "skill" ? "capability_unavailable" : "perceived_work_limit"),
          key + " threshold");
    limit.Numbers[key] = long.MaxValue;
    Check(Choose(a, limit).S("action") == "", key + " cannot wrap");
}

var paid = Offer("paid", 20);
paid.Numbers["risk"] = 6;
paid.Numbers["cost"] = 3;
var usual = Offer("usual", 10);
b.Numbers["risk"] = 2;
Check(Choose(a, usual, paid).S("choice") == "paid" && Choose(b, usual, paid).S("choice") == "usual",
      "changing only the person changes risk exposure at the same place");
b.Numbers["risk"] = 4;
var decline = Choose(b, paid);
Check(decline.S("reason") == "declined" && decline.S("choice") == "" && decline.S("action") == "" &&
      decline.S("intent") == "" && decline.N("score") == 0 && decline.N("score:paid") == -7, "negative work can be refused");
b.Numbers["risk"] = 1;
Check(Choose(a, paid).S("intent") != Choose(b, paid).S("intent"), "equal terms still bind different actors");
a.Text["commitment"] = "pledge";
a.Text["committed_choice"] = "usual";
a.Numbers["commitment_through"] = 12;
a.Numbers["continuation"] = 2;
var kept = Choose(a, usual, paid);
Check(kept.S("choice") == "usual" && kept.Refs.Contains("pledge") && kept.N("score:paid") == 11 &&
      select(a, 13, "home", "support", new[] { usual, paid }).S("choice") == "paid",
      "live promise applies only to the committed option and expires");
usual.Numbers["cost"] = 2;
Check(Choose(a, usual, paid).S("choice") == "paid", "increased cost can outweigh a promise");
var tie = Offer("alternate", 11);
var left = Choose(a, tie, paid);
var right = Choose(a, paid, tie);
Check(left.S("choice") == "alternate" && left.Text.SequenceEqual(right.Text) &&
      left.Numbers.SequenceEqual(right.Numbers) && left.Refs.SequenceEqual(right.Refs) &&
      left.S("reason:paid") == "tie_break", "ordinal ties and all evidence survive candidate reversal");
Check(a.N("hours") == 6 && paid.N("cost") == 3 && !paid.Text.ContainsKey("intent") &&
      Choose(a).S("reason") == "no_feasible_opportunity", "no spending, no input mutation, no phantom work");
var large = Offer("large", long.MaxValue);
large.Numbers["cost"] = long.MaxValue;
Check(Choose(b, large).S("reason") == "declined", "zero net value preserves the outside option");
large.Numbers["cost"] -= 9;
Check(Choose(b, large).N("score") == 9, "subtract large amounts before narrowing");
large.Numbers["benefit"] = long.MinValue;
Check(Choose(b, large).N("score:large") == int.MinValue, "negative utility cannot wrap into a benefit");
