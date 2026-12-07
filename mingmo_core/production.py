"""Pure batch-production rule; no clock, permits, delivery or persistent writes."""
from dataclasses import dataclass


@dataclass(frozen=True)
class BatchResult:
    produced: int
    remaining_target: int
    work_time_used: int
    material_left: int


def resolve_batch(target: int, available_work_time: int, available_material: int) -> BatchResult:
    """Evaluate input already validated and available at the production cutoff.

    Fixture conversion: one unit takes one unit of work-time and one material.
    Work-time measures capacity for this batch, not a stock of people.
    """
    if any(type(value) is not int or value < 0 for value in (target, available_work_time, available_material)):
        raise ValueError("target, work-time and material must be non-negative integers")
    output = min(target, available_work_time, available_material)
    return BatchResult(output, target - output, output, available_material - output)
