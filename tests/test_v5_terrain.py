"""Offline checks of the checked-in modern terrain reference."""
from pathlib import Path
import struct
import unittest
from unittest.mock import Mock

from tools import v5_terrain as terrain


class TerrainTests(unittest.TestCase):
    def test_every_cell(self):
        raw = terrain.verify(terrain.TARGET.read_text(encoding="ascii"))
        self.assertEqual(len(raw), 160 * 140 * 9)
        for offset in range(0, len(raw), 9):
            n, low, high = struct.unpack_from("<Hhh", raw, offset)
            total = int.from_bytes(raw[offset + 6:offset + 9], "little", signed=True)
            self.assertLessEqual(n, 900)
            if n:
                self.assertLessEqual(low * n, total)
                self.assertLessEqual(total, high * n)
            else:
                self.assertEqual((low, high, total), (0, 0, 0))

    def test_only_ocean_is_excluded(self):
        self.assertEqual(terrain.pack([-500] * 900), bytes(9))
        self.assertEqual(terrain.pack([-500, -7, 0, 1]),
                         struct.pack("<Hhh", 3, -7, 1) + b"\xfa\xff\xff")

    def test_reject_bad_grid(self):
        source = terrain.TARGET.read_text(encoding="ascii")
        with self.assertRaisesRegex(ValueError, "dimensions"):
            terrain.verify(terrain.render(bytes(9)))
        with self.assertRaisesRegex(ValueError, "SHA256"):
            terrain.verify(source.replace("AAAA", "BAAA", 1))

    def test_reject_bad_source(self):
        tile = Mock(spec=Path)
        tile.read_bytes.return_value = bytes(64)
        with self.assertRaisesRegex(ValueError, "size"):
            terrain.build(tile)
        tile.read_bytes.return_value = bytes(6000 * 10800 * 2)
        with self.assertRaisesRegex(ValueError, "SHA256"):
            terrain.build(tile)
