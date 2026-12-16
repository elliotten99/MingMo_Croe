using System.Reflection;
using MingMo.Core;

static class Scenario
{
    public const string Home = "suzhou", Edge = Home + ">songjiang", Inbound = "nanjing>" + Home;
    public const string Party = "outstation/" + Edge, Worker = "member/" + Home + "/household/";
    public const string Shift = "work_shift/" + Home, Offer = "work_offer/" + Home;
    public const long LocalFloor = 5;
    public const long Day = World.SecondsPerDay, Start = 123;

    public static World Open(int due = 0, long block = 0)
    {
        var options = Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
        var opening = Geography.Create(options);
        foreach (var region in opening.Regions.Values) region.MarketContacts.Clear();
        opening.Regions["songjiang"].Numbers["dependent_share_bp"] = 10000;
        opening.Regions[Home].Numbers["dependent_share_bp"] = 9000;

        void Letters(string from, string to, int day, int amount, long silver)
        {
            for (int i = 1; i <= amount; i++)
            {
                string claim = from + i;
                options.Parameters["v5/debt/" + claim] = new Record {
                    Text = { ["claim"] = claim, ["route"] = from + ">" + to, ["from"] = from, ["to"] = to },
                    Numbers = { ["silver"] = silver, ["due_day"] = day, ["start_second"] = Start }
                };
            }
        }

        Letters(Home, "songjiang", 1, 2, 10);
        if (due > 0) Letters("nanjing", Home, due, 13, 3);
        foreach (string role in new[] { "household/1", "household/2", "steward/1" })
            options.Parameters[$"v5/member/{Home}/{role}"] = new Record {
                Text = { ["id"] = "applicant" + role.Replace("/", "") }, Numbers = { ["risk"] = 1 }
            };
        options.Parameters[$"v5/member/{Home}/household/2"].Numbers["wage_floor"] = LocalFloor;

        // A small travel pack can run dry on a blocked route while home remains well supplied.
        var home = opening.Regions[Home];
        home.NeedPerMonth = 3 * home.People;
        home.Grain += 10 * home.People;
        if (block > 0)
            options.Parameters["v5/closure/unexpected"] = new Record {
                Text = { ["corridor"] = opening.Routes[Edge].Corridor },
                Numbers = { ["from"] = block, ["until"] = block + 12 * Day }
            };
        var rules = (IEnumerable<DomainRule>)typeof(Game)
            .GetMethod("Rules", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null)!;
        return new World(opening, options, rules);
    }
}
