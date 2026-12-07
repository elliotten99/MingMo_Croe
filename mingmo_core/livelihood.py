"""Pure, synthetic ten-day food and labour rules for regional accounts."""

from .contracts import integer
from . import native_parameters as policy


def _ceil_div(amount, divisor):
    return (amount + divisor - 1) // divisor


def settlement(*, people, base_people, base_yield, base_need, available,
               season_percent, shock_percent, previous_shortfall):
    """Return this period's quantities; the caller posts them to the local account.

    Base yield and need are whole grain units per period at the reference
    population. Available is the opening food stock. Both percentages retain
    output (100 is normal); the season can also give an above-normal harvest.
    """
    integer(base_people, 1)
    for value in (people, base_yield, base_need, available, season_percent,
                  shock_percent, previous_shortfall):
        integer(value)
    if shock_percent > 100:
        raise ValueError("retained yield after a shock must be between 0 and 100")

    need = _ceil_div(base_need * people, base_people)
    unable = 0
    if need and previous_shortfall:
        # A whole period without enough food removes at most half the labour
        # capacity in this fixture. The residents themselves remain present.
        missing = min(previous_shortfall, need)
        unable = min(people // policy.HUNGER_LABOR_DIVISOR,
                     _ceil_div(people * missing, policy.HUNGER_LABOR_DIVISOR * need))
    able_workers = people - unable

    numerator = base_yield * able_workers * season_percent * shock_percent
    denominator = base_people * 100 * 100
    # Round once to the nearest whole unit. Keep small positive yields visible.
    produced = max(policy.MIN_POSITIVE_YIELD, (numerator + denominator // 2) // denominator) if numerator else 0
    consumed = min(need, available + produced)
    return dict(produced=produced, consumed=consumed, unmet=need - consumed,
                able_workers=able_workers, need=need)


def migration_limit(people):
    return max(policy.MIN_GROUP_CAPACITY, people // policy.MIGRATION_DIVISOR)


def migration_size(people, unmet, spare, capacity):
    """Size one group using persistent unmet need and receiving/route slots.

    World supplies min(previous shortfall, current shortfall) as unmet. The
    receiving and route limits are counted in people. World records departures,
    journeys and arrivals. This period's staged departure cap is a fixture value.
    """
    for value in (people, unmet, spare, capacity):
        integer(value)
    return min(people, unmet, spare, capacity, migration_limit(people))
