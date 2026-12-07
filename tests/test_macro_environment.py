"""Independent physical/accounting examples for the pure macro environment."""
from copy import deepcopy
import json
import unittest

from mingmo_core.macro_environment import initial_state, plan_month


def content():
    region = dict(people=100, basin="lower", yield_per_month=100, need_per_month=20,
                  water_need=10, soil_capacity=10, opening_soil_water=10,
                  soil_evaporation_bp=0, yield_by_month_bp=[10000]*12,
                  crop_cycle_months=1, growing_months=list(range(1, 13)),
                  harvest_months=list(range(1, 13)))
    basin = dict(opening_water=100, storage_capacity=200,
                 recharge_by_month=[20]*12, evaporation_bp=0,
                 release_capacity=20, downstream=None, downstream_capacity=0)
    return dict(start_year=1640, start_month=1,
                regions={"exposed": deepcopy(region), "control": deepcopy(region)},
                basins={"lower": basin},
                nature_policy=dict(weather_variation_bp=0, birth_rate_bp=19,
                                   base_death_rate_bp=11, hunger_death_rate_bp=65,
                                   max_hunger_labor_loss_bp=4000))


def accounts(cfg):
    return {rid: dict(people=r["people"], grain=300, silver=17)
            for rid, r in cfg["regions"].items()}


def step(cfg, state, balances, month, modifiers=None, seed=0):
    offset = cfg["start_month"]+month-2
    return plan_month(month=month, day=month*30, year=cfg["start_year"]+offset//12,
                      month_of_year=offset%12+1, seed=seed, content=cfg, state=state,
                      accounts=balances, modifiers=modifiers or [], options={"shock": True})


def commit(balances, planned):
    """Test fixture acts as the sole economic account writer."""
    result = deepcopy(balances)
    for rid, p in planned["regions"].items():
        result[rid]["people"] += p["births"]-p["deaths"]
        result[rid]["grain"] += p["produced"]-p["consumed"]
    return result


def modifier(value=7500, target="exposed", start=1, end=12):
    return dict(target=target, channel="water_loss_bp", value=value,
                start_month=start, end_month=end, source="synthetic/drought/1640")


class MacroEnvironmentTests(unittest.TestCase):
    def assert_water(self, state):
        for budget in state["ledger"].values():
            self.assertEqual(budget["opening_water"]+budget["recharge"],
                             budget["closing_water"]+sum(budget[k] for k in
                             ("evaporation", "pressure_loss", "crop_use", "spill")))
            for row in budget["basins"].values():
                self.assertEqual(row["opening_water"]+row["incoming"]+row["recharge"],
                                 row["closing_water"]+sum(row[k] for k in
                                 ("evaporation", "pressure_loss", "irrigation", "outflow", "spill")))
            for row in budget["regions"].values():
                self.assertEqual(row["opening_soil"]+row["irrigation"], row["closing_soil"]+
                                 row["evaporation"]+row["pressure_loss"]+row["crop_use"])

    def test_pure_plan_leaves_only_original_accounts_authoritative(self):
        cfg = content()
        state, balances = initial_state(cfg), accounts(cfg)
        before = deepcopy((cfg, state, balances))
        planned = step(cfg, state, balances, 1)
        self.assertEqual((cfg, state, balances), before)
        self.assertEqual(set(planned), {"state", "regions", "facts"})
        self.assertEqual(planned["regions"]["exposed"]["produced"], 100)
        self.assertEqual(planned["regions"]["exposed"]["consumed"], 20)
        for row in planned["state"]["regions"].values():
            self.assertFalse({"people", "grain", "silver"} & row.keys())
        self.assertEqual(commit(balances, planned)["exposed"]["silver"], 17)
        self.assert_water(planned["state"])

    def test_actual_loss_exposure_and_stored_water_buffer(self):
        cfg, balances = content(), accounts(content())
        normal = step(cfg, initial_state(cfg), balances, 1)
        buffered = step(cfg, initial_state(cfg), balances, 1, [modifier(2500)])
        exposed = step(cfg, initial_state(cfg), balances, 1, [modifier(7500)])
        self.assertEqual(buffered["state"]["ledger"]["1"]["pressure_loss"], 5)
        self.assertEqual(buffered["regions"]["exposed"]["produced"], 100)
        self.assertEqual(exposed["state"]["ledger"]["1"]["pressure_loss"], 15)
        self.assertEqual(exposed["regions"]["exposed"]["water_percent"], 50)
        self.assertEqual(exposed["regions"]["exposed"]["produced"], 50)
        self.assertEqual(normal["regions"]["control"], exposed["regions"]["control"])
        self.assert_water(exposed["state"])

    def test_duplicate_source_applied_once_conflicting_source_rejected(self):
        cfg = content()
        args = cfg, initial_state(cfg), accounts(cfg), 1
        once = step(*args, [modifier()])
        self.assertEqual(once, step(*args, [modifier(), modifier()]))
        with self.assertRaises(ValueError):
            step(*args, [modifier(), modifier(9000)])
        for bad in (modifier(10001), modifier(target="absent"), modifier(start=2, end=1)):
            with self.assertRaises(ValueError):
                step(*args, [bad])

    def test_real_downstream_flow_cannot_be_used_before_arrival(self):
        cfg = content()
        cfg["regions"] = {"exposed": cfg["regions"]["exposed"]}
        cfg["regions"]["exposed"]["opening_soil_water"] = 0
        cfg["basins"]["lower"].update(opening_water=0, recharge_by_month=[0]*12)
        cfg["basins"]["upper"] = dict(opening_water=20, storage_capacity=20,
            recharge_by_month=[0]*12, evaporation_bp=0, release_capacity=0,
            downstream="lower", downstream_capacity=10)
        state, balances = initial_state(cfg), accounts(cfg)
        first = step(cfg, state, balances, 1)
        self.assertEqual(first["regions"]["exposed"]["produced"], 0)
        self.assertEqual(first["state"]["pending_flows"][0],
            dict(id="upper/1", origin="upper", destination="lower", amount=10,
                 departed_month=1, due_month=2))
        second = step(cfg, first["state"], commit(balances, first), 2)
        self.assertEqual(second["regions"]["exposed"]["produced"], 100)
        self.assertEqual(second["state"]["ledger"]["2"]["basins"]["lower"]["incoming"], 10)
        self.assert_water(second["state"])

    def test_earlier_water_deficit_carries_to_the_actual_harvest(self):
        cfg = content()
        cfg["regions"] = {"exposed": cfg["regions"]["exposed"]}
        r = cfg["regions"]["exposed"]
        r.update(crop_cycle_months=3, harvest_months=[3, 6, 9, 12])
        state, balances = initial_state(cfg), accounts(cfg)
        outputs = []
        for month in range(1, 4):
            planned = step(cfg, state, balances, month, [modifier(10000, end=1)])
            outputs.append(planned["regions"]["exposed"]["produced"])
            state, balances = planned["state"], commit(balances, planned)
        self.assertEqual(outputs, [0, 0, 66])
        self.assertEqual(state["regions"]["exposed"]["crop_water_sum"], 20)
        self.assertEqual(state["regions"]["exposed"]["crop_water_need"], 30)

    def test_harvest_boundaries_preserve_july_deficit_until_october(self):
        cfg = content()
        cfg["regions"] = {"exposed": cfg["regions"]["exposed"]}
        cfg["regions"]["exposed"].update(harvest_months=[6, 10], crop_cycle_months=3)
        mods = [modifier(10000, start=5, end=5),
                dict(modifier(10000, start=7, end=9), source="synthetic/second_drought")]
        state, balances = initial_state(cfg), accounts(cfg)
        produced = {}
        for month in range(1, 12):
            planned = step(cfg, state, balances, month, mods)
            produced[month] = planned["regions"]["exposed"]["produced"]
            state, balances = planned["state"], commit(balances, planned)
            if month == 10:
                self.assertEqual(state["regions"]["exposed"]["crop_started_month"], 7)
                self.assertEqual(state["regions"]["exposed"]["crop_water_sum"], 10)
                self.assertEqual(state["regions"]["exposed"]["crop_water_need"], 40)
        self.assertEqual(produced[6], 83)
        self.assertEqual(produced[10], 25)
        self.assertEqual(state["regions"]["exposed"]["crop_started_month"], 11)
        self.assertEqual(state["regions"]["exposed"]["crop_prior_exposure"], "after_observed_harvest")

    def test_actual_evaporation_spill_and_recovery_not_an_instant_bonus(self):
        cfg = content()
        cfg["basins"]["lower"].update(storage_capacity=100, evaporation_bp=1000)
        cfg["regions"]["exposed"]["soil_evaporation_bp"] = 1000
        balances = accounts(cfg)
        first = step(cfg, initial_state(cfg), balances, 1, [modifier(10000, end=1)])
        second = step(cfg, first["state"], commit(balances, first), 2)
        self.assertEqual(first["regions"]["exposed"]["water_percent"], 0)
        self.assertGreater(second["regions"]["exposed"]["water_percent"], 0)
        self.assertGreater(first["state"]["ledger"]["1"]["evaporation"], 0)
        self.assert_water(second["state"])
        cfg["basins"]["lower"].update(evaporation_bp=0, recharge_by_month=[1000]*12)
        spill = step(cfg, initial_state(cfg), balances, 1)
        self.assertGreater(spill["state"]["ledger"]["1"]["spill"], 0)
        self.assert_water(spill["state"])

    def test_nonzero_demography_carries_fractional_remainders(self):
        cfg = content()
        state, balances = initial_state(cfg), accounts(cfg)
        born = died = 0
        for month in range(1, 25):
            planned = step(cfg, state, balances, month)
            born += planned["regions"]["exposed"]["births"]
            died += planned["regions"]["exposed"]["deaths"]
            state, balances = planned["state"], commit(balances, planned)
        self.assertGreater(born, 0)
        self.assertGreater(died, 0)
        self.assertEqual(balances["exposed"]["people"], 100+born-died)
        self.assert_water(state)

    def test_hunger_reduces_later_labor_and_only_requests_migration(self):
        cfg = content()
        for r in cfg["regions"].values():
            r["yield_per_month"] = 0
        balances = accounts(cfg)
        for row in balances.values():
            row["grain"] = 0
        first = step(cfg, initial_state(cfg), balances, 1)
        self.assertEqual(first["regions"]["exposed"]["consumed"], 0)
        self.assertEqual(first["regions"]["exposed"]["able_workers"], 100)
        self.assertEqual(first["regions"]["exposed"]["migration_pressure"], 0)
        second = step(cfg, first["state"], commit(balances, first), 2)
        self.assertEqual(second["regions"]["exposed"]["able_workers"], 60)
        self.assertGreater(second["regions"]["exposed"]["migration_pressure"], 0)
        self.assertFalse(any("trip" in key or "transit" in key for key in second["state"]))

    def test_calendar_sequential_month_and_json_round_trip(self):
        cfg = content()
        cfg.update(start_year=1644, start_month=12)
        def run(round_trip):
            state, balances = initial_state(cfg), accounts(cfg)
            for month in range(1, 26):
                planned = step(cfg, state, balances, month, [modifier(end=9)])
                state, balances = planned["state"], commit(balances, planned)
                if round_trip and month in (1, 4, 12, 24):
                    state, balances = json.loads(json.dumps([state, balances]))
            return state, balances
        self.assertEqual(run(False), run(True))
        first = step(cfg, initial_state(cfg), accounts(cfg), 1)
        with self.assertRaises(ValueError):
            step(cfg, first["state"], accounts(cfg), 1)
        with self.assertRaises(ValueError):
            step(cfg, initial_state(cfg), accounts(cfg), 2)
        with self.assertRaises(ValueError):
            plan_month(month=1, day=30, year=1644, month_of_year=1, seed=0,
                       content=cfg, state=initial_state(cfg), accounts=accounts(cfg), modifiers=[], options={})

    def test_reject_negative_or_orphan_water_and_changed_content(self):
        cfg = content()
        for mutate in (lambda s: s["basins"]["lower"].update(water=-1),
                       lambda s: s["regions"]["exposed"].update(soil_water=11),
                       lambda s: s["pending_flows"].append(dict(id="ghost/1", origin="ghost",
                           destination="lower", amount=1, departed_month=1, due_month=2))):
            state = initial_state(cfg)
            mutate(state)
            with self.assertRaises(ValueError):
                step(cfg, state, accounts(cfg), 1)
        state = initial_state(cfg)
        cfg["regions"]["exposed"]["water_need"] += 1
        with self.assertRaises(ValueError):
            step(cfg, state, accounts(cfg), 1)

    def test_food_consumption_and_deaths_never_exceed_actual_resources(self):
        cfg = content()
        cfg["nature_policy"].update(base_death_rate_bp=10000, hunger_death_rate_bp=10000)
        balances = accounts(cfg)
        for row in balances.values():
            row.update(people=1, grain=0)
        planned = step(cfg, initial_state(cfg), balances, 1, [modifier(10000)])
        for rid, p in planned["regions"].items():
            self.assertLessEqual(p["consumed"], balances[rid]["grain"]+p["produced"])
            self.assertLessEqual(p["deaths"], balances[rid]["people"]+p["births"])
            self.assertTrue(all(type(value) is int and value >= 0 for value in p.values()))


if __name__ == "__main__":
    unittest.main()
