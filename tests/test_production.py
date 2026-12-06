import unittest

from mingmo_core.production import BatchResult, resolve_batch


class ProductionTests(unittest.TestCase):
    def test_only_correct_bottleneck_rescue_increases_output(self):
        for work, material, add_work, add_material in ((1, 2, 1, 0), (2, 1, 0, 1)):
            with self.subTest(work=work, material=material):
                self.assertEqual(resolve_batch(2, work, material).produced, 1)
                self.assertEqual(resolve_batch(2, work + add_work, material + add_material).produced, 2)
                self.assertEqual(resolve_batch(2, work + add_material, material + add_work).produced, 1)

    def test_only_actual_output_uses_material_and_time(self):
        self.assertEqual(resolve_batch(2, 1, 3), BatchResult(1, 1, 1, 2))
        self.assertEqual(resolve_batch(1, 3, 2), BatchResult(1, 0, 1, 1))
        self.assertEqual(resolve_batch(2, 0, 3), BatchResult(0, 2, 0, 3))

    def test_rejects_negative_boolean_and_fractional_inputs(self):
        for values in ((-1, 2, 2), (2, -1, 2), (2, 2, -1), (2, True, 2), (2, 2, 1.5)):
            with self.subTest(values=values), self.assertRaises(ValueError):
                resolve_batch(*values)
