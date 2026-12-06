"""Run a tiny deterministic shipment demonstration."""
import json
from .world import World


def main():
    world = World(stocks={"west": 12, "east": 0})
    world.dispatch("demo-1", "west", "east", 5, 2)
    world.advance_to(2)
    print(json.dumps(world.snapshot(), sort_keys=True))


if __name__ == "__main__":
    main()
