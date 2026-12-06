"""Shipping contracts for the offline world simulation."""

import json
import unittest

from mingmo_core.world import World


def world_with_shipments() -> World:
    world = World(stocks={"west": 12, "east": 0})
    world.dispatch("grain-001", "west", "east", 5, 2)
    world.dispatch("grain-002", "west", "east", 2, 4)
    return world


class WorldTests(unittest.TestCase):
    def test_stock_transfers_only_on_arrival(self):
        world = World(stocks={"west": 12, "east": 0})
        world.dispatch("grain-001", "west", "east", 5, 2)
        self.assertEqual(world.stocks, {"west": 7, "east": 0})
        self.assertEqual(len(world.pending), 1)

        world.advance_to(1)
        self.assertEqual(world.stocks, {"west": 7, "east": 0})
        self.assertEqual(len(world.pending), 1)

        world.advance_to(2)
        self.assertEqual(world.day, 2)
        self.assertEqual(world.stocks, {"west": 7, "east": 5})
        self.assertEqual(len(world.pending), 0)

        world.advance_to(5)
        self.assertEqual(world.stocks, {"west": 7, "east": 5})

    def test_duplicate_dispatch_rejected_both_in_transit_and_after_delivery(self):
        world = World(stocks={"west": 12, "east": 0})
        world.dispatch("grain-001", "west", "east", 5, 2)
        for day in (1, 2):
            with self.subTest(day=day):
                world.advance_to(day)
                before = json.dumps(world.snapshot(), sort_keys=True)
                with self.assertRaises(ValueError):
                    world.dispatch("grain-001", "west", "east", 5, 2)
                self.assertEqual(json.dumps(world.snapshot(), sort_keys=True), before)

    def test_invalid_dispatch_does_not_mutate_world(self):
        for amount, duration in ((0, 2), (-1, 2), (13, 2), (1, 0), (1, -1)):
            with self.subTest(amount=amount, duration=duration):
                world = World(stocks={"west": 12, "east": 0})
                before = json.dumps(world.snapshot(), sort_keys=True)
                with self.assertRaises(ValueError):
                    world.dispatch("invalid", "west", "east", amount, duration)
                self.assertEqual(json.dumps(world.snapshot(), sort_keys=True), before)

    def test_batch_stepwise_and_mid_transit_reload_produce_same_state(self):
        batch = world_with_shipments()
        batch.advance_to(5)

        stepwise = world_with_shipments()
        for day in range(1, 6):
            stepwise.advance_to(day)
        self.assertEqual(stepwise.snapshot(), batch.snapshot())

        partial = world_with_shipments()
        partial.advance_to(3)
        self.assertEqual(len(partial.pending), 1)
        reloaded = World.from_snapshot(json.loads(json.dumps(partial.snapshot())))
        self.assertEqual(reloaded.snapshot(), partial.snapshot())
        reloaded.advance_to(5)
        self.assertEqual(reloaded.snapshot(), batch.snapshot())


if __name__ == "__main__":
    unittest.main()
