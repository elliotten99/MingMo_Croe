"""Run the aggregate world, or explicitly replay the original shipping fixture."""
import json
import sys
from .world import World


def shipping_demo():
    world = World(stocks={"west": 12, "east": 0})
    world.dispatch("demo-1", "west", "east", 5, 2)
    world.advance_to(2)
    print(json.dumps(world.snapshot(), sort_keys=True))


if __name__ == "__main__":
    if sys.argv[1:] == ["--legacy-shipping"]:
        shipping_demo()
    else:
        from .regional_demo import main
        main()
