using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MingMo.Core
{
    // A one-period spinning offer from the local producer. Workers, stock and
    // wages remain under the common world's physical and financial clearing.
    public static class PrivateEmployment
    {
        public const string Group = "textile_workers";
        public const string Task = "cotton_spinning";

        public static void Plan(MonthInput input, DomainPlan offers) =>
            Plan(input, offers, recruiting: false);

        // Demand can be advertised before the current shift has a labour pool.
        // Yesterday's headcount is neither current availability nor assent.
        public static void PlanRecruitment(MonthInput input, DomainPlan offers) =>
            Plan(input, offers, recruiting: true);

        internal static bool VariableWages(WorldOptions options) =>
            Game.ReadBaseline(options) == Game.WorldBaseline &&
            (!options.Parameters.TryGetValue("v5/autonomy", out var mode) || mode.N("enabled", 1) == 1);

        // The price and upper limit are the employer's own posted terms.
        // Neither a later cash inflow nor a changed worker pool can revise them.
        internal static void Plan(MonthInput input, DomainPlan offers, bool recruiting,
            Func<string, Record> posted = null, Func<string, Fact> previousOrder = null)
        {
            if (!input.Options.Parameters.TryGetValue("private_employment", out var policy) ||
                policy.N("enabled") != 1 || (recruiting && policy.N("payment_enabled", 1) != 1)) return;

            bool ownCapital = Game.IsEmploymentBaseline(input.Options);
            bool world = Game.ReadBaseline(input.Options) == Game.WorldBaseline;
            foreach (var region in input.Opening.Regions.Values)
            {
                long stop = policy.N("stop_new/" + region.Id);
                if (stop > 0 && input.Month >= stop) continue;
                var account = input.Accounts[region.Id];
                long frames = region.N("textile_frames");
                if (ownCapital) frames -= account.N("contracted_spinning_frames");
                if (!input.State.Rows.TryGetValue(region.Id, out var previous)) continue;
                long labor = previous.N("labor_requested");
                if (!recruiting) labor = Math.Min(account.NonfarmWorkers, labor);
                if (account.People <= 0 || account.Fiber <= 0 || frames <= 0 || labor <= 0) continue;

                // The producer can observe the same local household use as
                // Nonfarm.Process. Cotton spun now can be woven only later.
                long currentNeed = 1 + (account.People - 1) / 160;
                if (input.Environment.Rows.TryGetValue("production/"+region.Id,out var shop))
                    currentNeed = shop.N(Continuity.WearClock.Need,currentNeed);
                long missingCloth = Math.Max(0, currentNeed - account.Cloth);
                long missingYarn = Math.Max(0, currentNeed + missingCloth - account.Yarn);
                if (missingCloth == 0 || missingYarn == 0) continue;
                long hours = Math.Min(Math.Min(account.Fiber, frames), Math.Min(labor, missingYarn));
                long retained = Math.Max(2, account.Need / 3);
                long free = Math.Max(0, account.Silver - account.WorkingCapital - retained);
                if (ownCapital) free = Math.Max(0, free - account.N("due_cash_reserve"));
                if (!ownCapital) free = Math.Min(free, account.N("earned_wage_budget"));
                if (free <= 0) continue;

                var sources = new List<(string Id, long Amount)>();
                long funded = 0;
                foreach (var receipt in Earnings(input, region.Id))
                {
                    long available = Math.Min(receipt.Values.N("silver"), account.N("earned_wage_receipt/" + receipt.Id));
                    if (available <= 0) continue;
                    long take = Math.Min(free - funded, available);
                    sources.Add((receipt.Id, take));
                    funded += take;
                    if (funded == free) break;
                }
                long capital = ownCapital ? account.N("own_wage_capital", world ? 0 : free - funded) : 0;
                long budget = checked(funded + Math.Min(free - funded, Math.Max(0, capital)));
                long rate = 1;
                if (posted != null)
                {
                    var terms = posted(region.Id);
                    if (terms == null) continue;
                    hours = Math.Min(hours, terms.N("hours"));
                    rate = terms.N("unit_wage");
                }
                else if (recruiting && VariableWages(input.Options))
                {
                    if (budget == 0) continue;
                    if (!policy.Numbers.TryGetValue("controlled_piece_rate", out rate))
                        rate = Continuity.Piecework.Quote(previousOrder?.Invoke(region.Id), budget, hours).Rate;
                }
                if (rate <= 0) throw new InvalidOperationException("A spinning piece requires a positive wage.");
                hours = Math.Min(hours, budget / rate);
                if (hours <= 0) continue;
                long reserve = checked(hours * rate);
                var offer = new Fact {Topic = "private_wage_offer", Subject = region.Id,
                    Basis = "regional-accounts/" + region.Id + "/" + input.Month.ToString(CultureInfo.InvariantCulture)};
                offer.Text["employer"] = region.Id;
                offer.Text["group"] = Group;
                offer.Text["task"] = Task;
                offer.Numbers["as_of"] = input.Month;
                // Receipts identify a share of on-hand silver. Never add them
                // to the balance or spend money reserved for input purchases.
                offer.Numbers["hours"] = hours;
                if (ownCapital) offer.Numbers["own_capital"] = Math.Max(0, reserve - funded);
                offer.Numbers["unit_wage"] = rate;
                offer.Numbers["household_need"] = currentNeed;
                offer.Numbers["cloth_unmet"] = missingCloth;
                offer.Numbers["yarn_needed"] = missingYarn;
                foreach (var source in sources)
                {
                    if (reserve <= 0) break;
                    offer.Refs.Add(source.Id);
                    reserve -= Math.Min(reserve, source.Amount);
                }
                if (offer.N("own_capital") > 0) offer.Refs.Add("capital/" + offer.Basis);
                offers.Facts.Add(offer);
            }
        }

        internal static bool EarnedLivelihood(MonthInput input) =>
            input.Options.Parameters.TryGetValue("earned_livelihood", out var livelihood) && livelihood.N("enabled") == 1 &&
            input.Options.Parameters.TryGetValue("private_employment", out var work) && work.N("enabled") == 1;

        private static IEnumerable<Observation> Earnings(MonthInput input, string owner)
        {
            string address = "region:" + owner;
            var receipts = input.Observations(address, "fiber_paid");
            if (EarnedLivelihood(input))
                receipts = receipts.Concat(input.Observations(address, "trade_paid"))
                    .Concat(input.Observations(address, "merchant_payment_received"));

            return receipts.Where(o => {
                if (o.Status != "received" || o.SourceMonth >= o.ReceivedMonth || o.ReceivedMonth >= input.Month ||
                    o.Recipient != address || o.Values.S("origin") != owner || o.Values.N("silver") <= 0 ||
                    o.Values.N(o.Topic == "fiber_paid" ? "fiber" : "grain") <= 0 || o.Values.Refs.Count == 0) return false;
                string buyer = o.Values.S("destination");
                if (o.Topic == "merchant_payment_received" &&
                    (!input.Opening.PrivateHolders.TryGetValue(buyer, out var house) ||
                     house.Role != "port_merchants" || o.Values.S("merchant") != buyer)) return false;
                return o.Source == "region:" + (input.Opening.PrivateHolders.TryGetValue(buyer, out var firm) ? firm.Region : buyer);
            }).GroupBy(o => o.Id, StringComparer.Ordinal).Select(g => g.First())
                .OrderBy(o => o.ReceivedMonth).ThenBy(o => o.Id, StringComparer.Ordinal);
        }

        // The regional market passes its own uncommitted stock after its existing
        // resident, storage, transport and sale allocations. Nothing is booked here.
        internal static void QuoteWorkerFood(MonthInput input, DomainPlan plan, string region, long freeGrain)
        {
            if (freeGrain <= 0) return;
            var a = input.Accounts[region];
            if (a.People <= 0) return;
            var offer = new Fact { Topic = "worker_food_offer", Subject = region,
                Basis = "regional-accounts/" + region + "/" + input.Month.ToString(CultureInfo.InvariantCulture) };
            offer.Text["seller"] = region;
            offer.Text["buyer"] = "wage:" + region + ":" + Group;
            offer.Numbers["as_of"] = input.Month;
            offer.Numbers["valid_until"] = checked(input.Month + 3);
            offer.Numbers["grain"] = Math.Min(freeGrain, Math.Max(1, (a.Need + 2) / 3));
            offer.Numbers["unit_price"] = freeGrain > checked(2 * a.Need) ? 1 : 2;
            plan.Facts.Add(offer);
        }

        public static void OfferWorkerFood(MonthInput input, DomainPlan economy)
        {
            if (!EarnedLivelihood(input)) return;
            foreach (var offer in economy.Facts.Where(f => f.Topic == "worker_food_offer" && f.N("as_of") == input.Month))
            {
                string address = "region:" + offer.Subject;
                var values = new Record();
                foreach (var pair in offer.Numbers) values.Numbers.Add(pair.Key, pair.Value);
                foreach (var pair in offer.Text) values.Text.Add(pair.Key, pair.Value);
                values.Refs.Add(offer.Basis);
                economy.Signals.Add(new Signal { Sender = address, Recipient = address,
                    Topic = offer.Topic, Lag = 1, Values = values });
            }
        }
    }
}
