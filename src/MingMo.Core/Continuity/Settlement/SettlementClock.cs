using System;
using System.IO;
using System.Linq;
using System.Numerics;

namespace MingMo.Core.Continuity
{
    // Synthetic, anonymous groups of occupied places inside one aggregate.
    // Only AssetStock can add built places. No parcel, farm, route, household
    // identity or income is inferred from these classes.
    internal static class SettlementClock
    {
        internal const string Prefix = "settlement/";
        private const string Rural = "rural", Market = "market", Town = "town";
        private static readonly string[] Zones = { Rural, Market, Town };
        private static readonly int Shift = World.ProductiveSeconds(World.SecondsPerDay);
        internal static readonly int Cost = 2 * Shift; // one packing and one carrying shift
        // Daily workshops require a week of actual shifts. Monthly dockets
        // and deliveries must recur on different days within 1.5 periods.
        private const int Week = 7, Repeat = 45, Lapse = 30;

        internal static bool Enabled(WorldOptions options, out bool moves)
        {
            bool assets = BuildingAssets.Enabled(options);
            moves = true;
            if (!options.Parameters.TryGetValue("v5/settlements", out var policy)) return assets;
            if (policy == null || policy.Text.Count > 0 || policy.Refs.Count > 0 || policy.Numbers.Count == 0 ||
                policy.Numbers.Any(p => (p.Key != "enabled" && p.Key != "moves") || p.Value < 0 || p.Value > 1))
                throw new ArgumentException("Expected v5/settlements switches enabled and/or moves");
            bool enabled = policy.N("enabled", assets ? 1 : 0) == 1;
            moves = policy.N("moves", enabled ? 1 : 0) == 1;
            if ((enabled && !assets) || (!enabled && moves))
                throw new ArgumentException("Local relocation requires a housing register");
            return enabled;
        }

        private static long Vacant(Record r, string zone) => r.N("places/" + zone) - r.N("occupied/" + zone);
        private static void Plus(Record r, string key, long value) => r.Numbers[key] = checked(r.N(key) + value);

        internal static Record Open(RegionSpec region, AssetStock stock)
        {
            // A conservative starting footprint: one resident per existing
            // market link, frame or qualified service slot. The residual is
            // rural. Distribute any spare capacity in thirds, town first.
            long used = Math.Min(region.People, stock.UsableCapacity);
            long market = Math.Min(used, region.MarketContacts.Count);
            long town = Math.Min(used - market, region.N("textile_frames") + region.N("qualified_service_slots"));
            long spare = stock.UsableCapacity - used;
            var r = new Record {
                Text = { ["basis"] = stock.Basis, ["method"] = "synthetic_aggregate_places_v1", ["decision"] = "opening" },
                Numbers = { ["people"] = region.People, ["capacity"] = stock.UsableCapacity, ["built"] = stock.UsableCapacity,
                    ["occupied/rural"] = used - market - town, ["occupied/market"] = market, ["occupied/town"] = town,
                    ["unplaced"] = region.People - used, ["uncovered"] = region.People - used,
                    ["vacant"] = spare, ["available"] = spare, ["required_seconds"] = Cost }
            };
            for (int j = 0; j < Zones.Length; j++)
            {
                string z = Zones[j];
                r.Numbers["places/" + z] = r.N("occupied/" + z) + spare / 3 + (spare % 3 + j >= 3 ? 1 : 0);
            }
            return r;
        }

        private static void Release(Record r, bool moved)
        {
            if (moved)
            {
                Plus(r, "occupied/" + r.S("from"), -1);
                Plus(r, "occupied/" + r.S("to"), 1);
                Plus(r, "moves", 1);
                Plus(r, "entered/" + r.S("to"), 1);
                r.Numbers["last_transfer"] = r.N("day");
                r.Text["decision"] = "moved";
            }
            else
            {
                Plus(r, "abandoned_seconds", r.N("progress"));
                Plus(r, "cancellations", 1);
                r.Text["decision"] = "lapsed";
            }
            r.Numbers["held"] = r.Numbers["progress"] = 0;
        }

        // Only the preceding close can motivate a choice. A worker owns a
        // whole shift. Hours left after the last lift cannot fill a second
        // pre-booked shift. One resident place moves, never a new household.
        internal static Record Plan(int day, Record old, Record local, Record family, bool consent)
        {
            var r = EnvironmentRules.CloneRecord(old);
            var n = r.Numbers;
            n["day"] = day;
            n["workers"] = n["worked_today"] = n["stopped_today"] = n["finished_at"] = 0;
            long free = HouseholdShifts.Left(local);
            bool ready = family.N("household_units") > 0 && family.N("observed_people") > family.N("dependents") && free > 0;
            string Decide()
            {
                if (old.N("held") == 0)
                {
                    string to = "", from = Rural;
                    foreach (string z in new[] { Market, Town })
                        if (Demand(old, z) > 0 && Vacant(old, z) > 0) { to = z; break; }
                    if (to == "" && old.N("rural_active") == 1)
                        foreach (string z in new[] { Market, Town })
                            if (old.N(z + "_established") > 0 && old.N(z + "_active") == 0 &&
                                old.N("occupied/" + z) >= old.N(z + "_relay_target", 1) &&
                                day - old.N(z + "_last") > Lapse)
                            { from = z; to = Rural; break; }
                    if (to == "") return old.N("market_active") + old.N("town_active") > 0 ? "no_local_room" : "no_pull";
                    if (!consent) return "declined";
                    if (old.N("occupied/" + from) == 0) return "no_origin";
                    if (old.N("available") == 0 || Vacant(old, to) == 0) return "reserved_or_full";
                    if (!ready) return "no_crew";
                    if (old.N("short_meal") != 0) return "ration_first";
                    r.Text["from"] = from;
                    r.Text["to"] = to;
                    n["held"] = 1;
                    n["available"]--;
                    n["started"] = day;
                }
                else if (day - old.N("started") > Lapse && old.N(old.S("to") + "_active") == 0)
                {
                    Release(r, false);
                    n["available"]++;
                    return "lapsed";
                }
                if (!ready) return "no_crew";
                if (old.N("short_meal") != 0) return "ration_first";
                n["workers"] = 1;
                return "moving";
            }
            r.Text["decision"] = Decide();
            local.Numbers["moving_today"] = n["workers"];
            return r;
        }

        internal static void Attendance(Record r, long worked, long stopped, long finish, int elapsed)
        {
            var n = r.Numbers;
            n["worked_today"] = worked;
            n["stopped_today"] = stopped;
            n["finished_at"] = finish;
            Plus(r, "progress", worked);
            Plus(r, "person_seconds", worked);
            Plus(r, "weather_seconds", stopped);
            Plus(r, "idle_seconds", elapsed - worked - stopped);
            if (finish > 0) r.Text["decision"] = "awaiting_handover";
        }

        // Withdraw proportionately with a carried fractional share. The
        // three integer withdrawals sum to exactly the district loss.
        private static void Withdraw(Record r, string kind, long amount)
        {
            if (amount == 0) return;
            long Weight(string z) => kind == "vacant" ? Vacant(r, z) : r.N("occupied/" + z);
            long all = Zones.Sum(Weight);
            if (amount < 0 || amount > all) throw new InvalidOperationException("Invalid local withdrawal");
            long consumed = 0, taken = 0;
            foreach (string z in Zones)
            {
                consumed += Weight(z);
                long target = (long)((BigInteger)consumed * amount / all);
                long delta = target - taken;
                if (kind != "vacant") Plus(r, "occupied/" + z, -delta);
                if (kind != "exit")
                {
                    Plus(r, "places/" + z, -delta);
                    Plus(r, "offline/" + z, delta);
                }
                taken = target;
            }
        }

        // A relay alone supports one additional resident per centre, even
        // if many dwellings are empty. Local orders retain their own pull.
        private static long Demand(Record r, string zone)
        {
            if (r.N(zone + "_active") == 0) return 0;
            if (!r.Numbers.TryGetValue(zone + "_relay_target", out long target)) return long.MaxValue;
            return Math.Max(0, target - r.N("occupied/" + zone));
        }

        private static string Preferred(Record r) =>
            Demand(r, Market) > 0 ? Market : Demand(r, Town) > 0 ? Town : Rural;

        // Idle places absorb aggregate losses first. Repaired capacity
        // returns to the affected class. Only a certified NEW building
        // can enlarge the nominal stock, at the last observed preference.
        private static void Capacity(Record r, AssetStock stock)
        {
            long built = checked(stock.RecordedSites * stock.CapacityPerUnit);
            long added = built - r.N("built");
            if (added < 0) throw new InvalidOperationException("Recorded sites decreased");
            if (added > 0)
            {
                string zone = Preferred(r);
                long directed = Math.Min(added, Math.Max(0, Demand(r, zone) - Vacant(r, zone)));
                if (directed > 0) Plus(r, "places/" + zone, directed);
                if (added > directed) Plus(r, "places/" + Rural, added - directed);
            }
            long delta = checked(stock.UsableCapacity - r.N("capacity") - added);
            if (delta < 0)
            {
                long vacant = Math.Min(-delta, Zones.Sum(z => Vacant(r, z)));
                Withdraw(r, "vacant", vacant);
                Withdraw(r, "displaced", -delta - vacant);
            }
            else if (delta > 0)
                foreach (string z in Zones)
                {
                    long reopened = Math.Min(delta, r.N("offline/" + z));
                    Plus(r, "offline/" + z, -reopened);
                    Plus(r, "places/" + z, reopened);
                    delta -= reopened;
                }
            r.Numbers["built"] = built;
            r.Numbers["capacity"] = stock.UsableCapacity;
            r.Numbers["offline"] = built - stock.UsableCapacity;
        }

        internal static void Settle(Record r, AssetStock stock, Record vital, long inbound, Record board)
        {
            var n = r.Numbers;
            long exits = checked(vital.N("deaths") + vital.N("outgoing"));
            long intake = checked(vital.N("births") + vital.N("incoming"));
            long priorUnplaced = r.N("unplaced");
            // Births can precede departures on a cutoff. When the records
            // do not locate exits, release temporary places conservatively.
            long displacedExits = Math.Min(priorUnplaced, exits);
            Withdraw(r, "exit", Math.Min(exits - displacedExits, r.N("people") - priorUnplaced));
            Capacity(r, stock);
            n["people"] = checked(r.N("people") + intake - exits);
            n["arrived"] = vital.N("incoming");
            n["departed"] = vital.N("outgoing");
            long left = r.N("people") - Zones.Sum(z => r.N("occupied/" + z));
            void Admit(string zone, long limit = long.MaxValue)
            {
                // A named local hold survives if another free place can
                // serve the arrival. At full occupancy the hold must lapse.
                long held = r.N("people") < stock.UsableCapacity && r.S("to") == zone ? r.N("held") : 0;
                long take = Math.Min(Math.Min(left, limit), Math.Max(0, Vacant(r, zone) - held));
                Plus(r, "occupied/" + zone, take);
                left -= take;
            }
            // First placements and returns from temporary shelter draw on
            // the existing register. Never re-sort continuing residents.
            if (left > 0)
            {
                string preferred = Preferred(r);
                Admit(preferred, Demand(r, preferred));
                foreach (string zone in Zones) Admit(zone);
            }
            n["unplaced"] = left;
            bool reported = board != null && board.N("as_of") > r.N("shelter_period");
            if (reported) n["shelter_period"] = board.N("as_of");
            // Never refill a previously released temporary place from an
            // old certificate. New certificates already reflect vital changes.
            var authority = reported ? board : r;
            long released = reported ? Math.Max(0, board.N("people") - n["people"]) : displacedExits;
            long kin = Math.Max(0, authority.N("kin_hosted") - released);
            long lodge = Math.Max(0, authority.N("service_hosted") - Math.Max(0, released - authority.N("kin_hosted")));
            n["kin_hosted"] = Math.Min(left, kin);
            n["service_hosted"] = Math.Min(left - n["kin_hosted"], lodge);
            n["uncovered"] = left - n["kin_hosted"] - n["service_hosted"];
            n["vacant"] = Math.Max(0, stock.UsableCapacity - n["people"]);
            n["inbound"] = inbound;
            n["reserved"] = Math.Min(inbound, n["vacant"]);
            n["incoming_wait"] = inbound - n["reserved"];
            Plus(r, "shift_days", r.N("workers"));
            if (r.N("held") == 1)
            {
                // Arrivals and loss of housing take priority over an
                // unverified handover. Lost effort is never refunded.
                if (r.N("occupied/" + r.S("from")) < 1 || Vacant(r, r.S("to")) < 1 || n["vacant"] == n["reserved"])
                    Release(r, false);
                else if (r.N("progress") == Cost) Release(r, true);
            }
            n["available"] = n["vacant"] - n["reserved"] - r.N("held");
            foreach (string z in Zones)
            {
                long empty = Vacant(r, z);
                Plus(r, "vacant_place_days/" + z, empty);
                n["vacancy_days/" + z] = empty == 0 ? 0 : checked(r.N("vacancy_days/" + z) + 1);
            }
        }

        internal static void ValidateRelay(Record r, Record carrier, long today)
        {
            checked
            {
                if (r.N("through_wear") + r.N("through_serviced") != carrier.N("through_total") + today ||
                    r.N("through_wear") > carrier.N("wear") + today ||
                    r.N("through_serviced") > carrier.N("maintained"))
                    throw new InvalidDataException("Unbalanced through service at " + carrier.S("region"));
            }
        }

        // This is attribution within the carrier's already paid maintenance
        // shift. Charge terminal wear first, so only work that necessarily
        // cleared earlier through wear can support a local service place.
        private static bool RelayService(Record r, Record carrier, long through)
        {
            if (carrier == null || (through == 0 && r.N("through_wear") == 0)) return false;
            long pending = r.N("through_wear");
            long repaired = Math.Max(0, pending - carrier.N("wear"));
            r.Numbers["through_wear"] = checked(pending - repaired + through);
            Plus(r, "through_serviced", repaired);
            ValidateRelay(r, carrier, through);
            if (repaired == 0) return false;
            if (carrier.S("completed") != "maintenance" || carrier.N("worked_today") <= 0 ||
                repaired > carrier.N("wear_unit"))
                throw new InvalidDataException("Missing local maintenance shift");

            // Model assumption: repeated passage must account for a majority
            // of a local repair batch. A backlog cannot renew the same visit.
            long last = r.N("passage_day");
            return repaired > carrier.N("wear_unit") / 2 && last > r.N("relay_day") &&
                last == r.N("passage_repeat") && r.N("day") - last <= Lapse;
        }

        // No multiplier on output. The household first observes work,
        // actual unloads and cleared receipts. A repeated day of business
        // can sustain a centre, quotes and travel reservations cannot.
        internal static void Observe(Record r, Record local, long office, long cargo, long receipts,
            Record carrier, long through)
        {
            var n = r.Numbers;
            long day = n["day"];
            n["observed_through"] = day;
            n["grain_area"] = local.N("prod_area");
            long field = checked(local.N("prod_farm") * (Shift - local.N("weather_farm_lost")));
            long shop = checked(local.N("prod_work_today") * Shift + local.N("prod_work_today_remainder"));
            n["field_seconds"] = field;
            n["shop_seconds"] = shop;
            n["office_sessions"] = office;
            n["cargo"] = cargo;
            n["receipts"] = receipts;
            n["short_meal"] = local.N("need") > local.N("eaten") ? 1 : 0;
            void Recurring(string key, bool seen)
            {
                if (!seen) return;
                if (r.N(key + "_day") > 0 && day - r.N(key + "_day") <= Repeat)
                    n[key + "_repeat"] = day;
                n[key + "_day"] = day;
                Plus(r, key + "_days", 1);
            }
            void Active(string zone, bool signal, bool relay = false)
            {
                string target = zone + "_relay_target";
                if (signal) n.Remove(target);
                else if (relay && r.N(zone + "_active") == 0)
                    n[target] = checked(r.N("occupied/" + zone) + 1);
                if (signal || relay)
                {
                    n[zone + "_last"] = day;
                    if (r.N(zone + "_established") == 0) n[zone + "_established"] = day;
                }
                n[zone + "_active"] = r.N(zone + "_last") > 0 && day - r.N(zone + "_last") <= Lapse ? 1 : 0;
            }
            bool service = RelayService(r, carrier, through);
            Recurring("relay", service);
            Recurring("passage", through > 0);
            Recurring("trade", cargo > 0 || receipts > 0);
            Recurring("office", office > 0);
            n["shop_run"] = shop >= Shift ? checked(r.N("shop_run") + 1) : 0;
            n["field_run"] = field >= Shift ? checked(r.N("field_run") + 1) : 0;
            bool organized = service && r.N("relay_repeat") == day && carrier.N("teams") > 0;
            Active(Town, n["shop_run"] >= Week || r.N("office_repeat") == day, organized);
            Active(Market, r.N("trade_repeat") == day, service);
            Active(Rural, n["field_run"] >= Week);
        }

        internal static void Validate(Record r, int day, long people, AssetStock stock, long inbound, Record local)
        {
            checked
            {
                HouseholdShifts.Left(local);
                if (r.N("observed_through") != day || r.N("day") != day || r.N("people") != people || r.S("basis") != stock.Basis ||
                    r.N("capacity") != stock.UsableCapacity || r.N("built") != stock.RecordedSites * stock.CapacityPerUnit ||
                    r.N("offline") + r.N("capacity") != r.N("built") ||
                    Zones.Sum(z => r.N("offline/" + z)) != r.N("offline") ||
                    Zones.Sum(z => r.N("places/" + z)) != r.N("capacity") ||
                    Zones.Sum(z => r.N("occupied/" + z)) != Math.Min(people, stock.UsableCapacity) ||
                    Zones.Any(z => Vacant(r, z) < 0) || r.Numbers.Values.Any(v => v < 0) ||
                    r.N("unplaced") != Math.Max(0, people - stock.UsableCapacity) ||
                    r.N("unplaced") != r.N("kin_hosted") + r.N("service_hosted") + r.N("uncovered") ||
                    r.N("vacant") != Math.Max(0, stock.UsableCapacity - people) ||
                    r.N("reserved") + r.N("held") + r.N("available") + r.N("warning_held") != r.N("vacant") ||
                    r.N("inbound") != inbound || r.N("reserved") != Math.Min(inbound, r.N("vacant")) ||
                    r.N("reserved") + r.N("incoming_wait") != inbound || r.N("held") > 1 ||
                    (r.N("held") == 1 && (Vacant(r, r.S("to")) < 1 || r.N("occupied/" + r.S("from")) < 1)) ||
                    r.N("workers") != local.N("moving_today") || r.N("workers") > 1 ||
                    r.N("shift_days") * Shift != r.N("person_seconds") + r.N("weather_seconds") + r.N("idle_seconds") ||
                    r.N("person_seconds") != r.N("moves") * Cost + r.N("abandoned_seconds") + r.N("progress") ||
                    r.N("progress") >= Cost || (r.N("held") == 0 && r.N("progress") != 0))
                    throw new InvalidDataException("Invalid settlement, shelter or moving time at " + stock.Region);
            }
        }
    }
}
