using System.Reflection;
using MingMo.Core;

sealed record Scenario(int Count = 10, long Value = 1, long Dependents = 10000,
    int FirstRisk = 1, int Care = 0, int ManagerRisk = 1, bool NoFood = false,
    bool NoCash = false, long BlockAt = 0, int InboundDay = 0)
{
    public const string From = "suzhou", To = "songjiang", Edge = From + ">" + To;
    public const string Party = "outstation/" + Edge;
    public const long Day = World.SecondsPerDay, Delay = 2 * Day;
    public long Principal => Count * Value;

    public World Open(string save = null)
    {
        var options = Game.PrepareNewOptions(new WorldOptions(), Game.WorldBaseline);
        var opening = Geography.Create(options);
        foreach (var region in opening.Regions.Values) region.MarketContacts.Clear();
        opening.Regions[To].Numbers["dependent_share_bp"] = Dependents;
        if (NoFood) opening.Regions[From].Grain = 0;
        if (NoCash) opening.Regions[From].Silver = Principal;

        // Each delivery uses the real debt, transport and terminal clocks.
        // Profiles identify possible applicants, never an assigned roster.
        for (int i = 1; i <= Count; i++)
        {
            string claim = "letter" + i;
            options.Parameters["v5/debt/" + claim] = new Record {
                Text = { ["claim"] = claim, ["route"] = Edge, ["from"] = From, ["to"] = To },
                Numbers = { ["silver"] = Value, ["due_day"] = 1, ["start_second"] = 123 }
            };
            options.Parameters[$"v5/member/{From}/household/{i}"] = new Record {
                Text = { ["id"] = "applicant" + i },
                Numbers = { ["risk"] = i == 1 ? FirstRisk : 1, ["care"] = Care }
            };
        }
        options.Parameters[$"v5/member/{From}/steward/1"] = new Record {
            Text = { ["id"] = "subscriber" }, Numbers = { ["risk"] = ManagerRisk }
        };
        if (InboundDay > 0)
        {
            opening.Regions[From].Numbers["dependent_share_bp"] = 9000;
            for (int i = 1; i <= 22; i++)
                options.Parameters["v5/debt/in" + i] = new Record {
                    Text = { ["claim"] = "in" + i, ["route"] = "nanjing>" + From, ["from"] = "nanjing", ["to"] = From },
                    Numbers = { ["silver"] = 3, ["due_day"] = InboundDay, ["start_second"] = 123 }
                };
        }
        if (BlockAt > 0)
            options.Parameters["v5/closure/unexpected"] = new Record {
                Text = { ["corridor"] = opening.Routes[Edge].Corridor },
                Numbers = { ["from"] = BlockAt, ["until"] = BlockAt + Delay }
            };
        var rules = (IEnumerable<DomainRule>)typeof(Game)
            .GetMethod("Rules", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null)!;
        return save == null ? new World(opening, options, rules) : World.Load(save, opening, options, rules);
    }
}
