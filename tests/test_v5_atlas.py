"""Offline verification for the complete regional transport graph."""
from pathlib import Path
import tempfile
import shutil
import unittest

from tools import v5_atlas as atlas


class AtlasTests(unittest.TestCase):
    def test_compiled_map_and_inherited_network(self):
        sites, lines, edges = atlas.read()
        self.assertGreaterEqual(len(sites),125)
        groups,corridors = atlas.coverage()
        self.assertEqual({frozenset(pair) for pair in lines}, set(corridors))
        self.assertEqual(len(lines), len(corridors))
        self.assertCountEqual([x["group"] for x in sites.values() if x["role"]=="hub"], groups)
        self.assertEqual(sites["suzhou"]["geonames"],"1886760")
        self.assertEqual(sites["jining"]["geonames"],"1805518")
        self.assertEqual(sites["zhangzhou"]["geonames"],"1785018")
        self.assertEqual(sites["songjiang"]["gazetteer"],"40/松江府")
        self.assertTrue(all(p["country"]=="" for p in sites.values() if p["source"]=="scenario"))
        self.assertEqual(atlas.verify(),atlas.TARGET.read_text(encoding="utf8"))
        self.assertGreater(len(edges),len(sites))

    def reject(self,table,old,new):
        with tempfile.TemporaryDirectory() as folder:
            d=Path(folder)/"atlas"
            shutil.copytree(atlas.DATA,d)
            p=d/(table+".csv")
            text=p.read_text(encoding="utf8")
            self.assertIn(old,text)
            p.write_text(text.replace(old,new,1),encoding="utf8")
            with self.assertRaises(ValueError):
                atlas.verify(d)

    def test_reject_duplicate_wrong_or_dangling_sites(self):
        self.reject("sites","1886760","1794035")
        self.reject("sites","12059538","3130408")
        self.reject("sites","40/蘇州府","99/蘇州府")
        self.reject("corridors","canal/tongli","canal/tongli canal/tongli")
        self.reject("corridors","suzhou,songjiang,suzhou ","suzhou,songjiang,songjiang ")
        self.reject("links","wujiang,canal,tongli","wujiang,canal,unknown")
        self.reject("links","wujiang,canal,tongli","tongli,canal,wujiang2")
        self.reject("corridors","sea/yellow_sea","road/yellow_sea")

    def test_no_ocean_highway_or_terrestrial_open_water(self):
        atlas.check_surface("road",11,11)
        atlas.check_surface("sea",11,0)
        atlas.check_surface("estuary",11,4)
        for mode,land in (("road",10),("sea",1),("canal",3),("road",15),("sea",-1)):
            with self.assertRaises(ValueError):
                atlas.check_surface(mode,11,land)

    def test_inconsistent_segment_metrics_are_not_compiled(self):
        self.reject("segments",",road,",",canal,")
        self.reject("sites","12059538","12059539")
        self.reject("sites","40/蘇州府","40/不存在")
