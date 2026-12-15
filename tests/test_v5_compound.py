"""Matched W11 worlds. Explicitly break each of the plausible shortcuts."""
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
import v5_compound as study


def row(mask, day):
    local = dict(opening=2, monthly=30, people=2, births=0, deaths=0, incoming=0,
                 outgoing=0, opened=2, need=int(day>0), consumed=int(day>0), shortfall=0,
                 substitute=0, grain=10, silver=2)
    record = dict(mask=mask, day=day, date=study.closed_date(day), seed=0, source="e"*64,
                  config=f"{mask:064x}", fingerprint="a"*64 if day <= 30 else "", transit=0, passage=[],
                  regions={k:dict(local) for k in study.SITES},
                  hits=dict.fromkeys(study.FACTORS,0),
                  evidence=dict(climate=None,credit=[],migration=None,office=[]))
    def active(bit):
        return mask==16 or mask&bit
    def when(i):
        return day==60+(i*30 if mask==16 else 0)
    if active(1) and when(0):
        record["hits"]["climate"]=17
        record["evidence"]["climate"]=dict(basin="huai_lower",rain=20,prior=0,lost=17,net=3,rem=0)
    if active(2) and when(1):
        record["hits"]["credit"]=2
        record["evidence"]["credit"]=[dict(lender="bank",before=2,after=0)]
    if active(4) and when(2):
        record["hits"]["migration"]=2
        record["evidence"]["migration"]=dict(before=2,after=0,pressure=3,unsheltered=1)
    if active(8) and when(3):
        record["hits"]["office"]=1
        record["evidence"]["office"]=[dict(id="note",sent=day-4,arrived=day-1,eligible=day)]
    events=dict(requests=[],loans=[],migration=None,released=[])
    if active(8) and day==(151 if mask==16 else 61):
        events["released"]=[dict(id="note",topic="stat",received=day,readable=day+1)]
    record["events"]=events
    if mask==3 and day in (60,61):
        record["regions"]["jianghuai"].update(consumed=0,shortfall=1)
    return record


def read(mask, mutate=None, end=270):
    def rows():
        for d in range(end+1):
            v=row(mask,d)
            if mutate: mutate(v)
            yield v
    return study.audit_arm(rows(),mask,0,270,"e"*64)


class CompoundTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.arms={m:read(m) for m in study.MASKS}

    def test_joint_effect_is_paired_and_world_peak_is_synchronous(self):
        report=study.compare(self.arms)
        self.assertTrue(report["activated"])
        package=study.summary([report],270)
        self.assertEqual(package["paired"]["climate+credit"]["world"]["median"],4)
        self.assertEqual(report["joint"]["climate+credit"]["world"]["gap_days"],4)
        self.assertEqual(report["joint"]["climate+credit"]["nanjing"]["gap_days"],0)
        self.assertEqual(len(report["joint"]),6)
        self.assertNotIn("staggered",report["joint"])
        self.assertEqual(self.arms[3]["areas"]["world"]["peak_day"],60)
        def later(v):
            if v["day"]==62: v["regions"]["nanjing"].update(shortfall=1,consumed=0)
        self.assertEqual(read(3,later)["areas"]["world"]["peak_gap_days"],2)

    def test_scope_before_and_after(self):
        for missing in (0,8,3,15,16):
            with self.assertRaisesRegex(ValueError,"13"):
                study.compare({m:a for m,a in self.arms.items() if m!=missing})
        for mutate in (lambda v:v.update(fingerprint="b"*64),
                       lambda v:v["regions"]["jianghuai"].update(silver=1)):
            bad=read(8,lambda v:mutate(v) if v["day"]==30 else None)
            with self.assertRaisesRegex(ValueError,"before"):
                study.compare({**self.arms,8:bad})
        with self.assertRaisesRegex(ValueError,"incomplete"):
            read(0,end=269)

    def test_released_mail_and_real_financing(self):
        self.assertEqual(self.arms[8]["activity"]["released"],1)
        self.assertEqual(self.arms[8]["periods"]["D31-180"]["released"],1)
        self.assertEqual(self.arms[8]["periods"]["D1-30"].get("released",0),0)
        for invalid in (
            lambda v:v["events"]["released"].clear(),
            lambda v:v["events"]["released"][0].update(readable=61),
            lambda v:v["events"].update(loans=[dict(id="a",lender="A",silver=1)])):
            with self.assertRaises(ValueError):
                read(8,lambda v:invalid(v) if v["day"]==61 else None)
        def actual(v):
            if v["day"]!=60:return
            v["events"]["requests"]=[dict(id="r",lender="A",limit=4)]
            v["events"]["loans"]=[dict(id="l",lender="A",silver=1)]
        obs=read(0,actual)["activity"]
        self.assertEqual((obs["credit_requested"],obs["loan_dispatched"]),(4,1))

    def test_debits_and_ownership(self):
        for mutation in (
            lambda v:v.update(transit=1),
            lambda v:v["regions"].pop("nanjing"),
            lambda v:v["regions"]["nanjing"].update(shortfall=1),
            lambda v:v["regions"]["nanjing"].update(substitute=2),
            lambda v:v["regions"]["nanjing"].update(outgoing=1),
            lambda v:v["regions"]["nanjing"].update(people=True),
            lambda v:v.update(seed=1),
            lambda v:v.update(source="f"*64)):
            with self.assertRaises(ValueError):
                read(0,lambda v:mutation(v) if v["day"]==2 else None)

    def test_passage_charges_by_unique_party_and_meal_day(self):
        def party(v):
            d=v["day"]
            if d>=60:
                v["regions"]["jianghuai"].update(people=0,opened=2 if d==60 else 0,outgoing=2)
            if d>=61:
                v["regions"]["nanjing"].update(people=4,opened=2 if d==61 else 4,incoming=2)
            if d in (60,61):
                v["transit"]=2*int(d==60)
                v["passage"]=[dict(id="p",origin="jianghuai",destination="nanjing",people=2,carry=0,scale=60,
                                   sent=60,arrived=0 if d==60 else 61,need=d-60,consumed=0,
                                   passage_shortfall=d-60)]
        data=read(0,party)
        self.assertEqual(data["passage"]["gap_days"],2)
        self.assertEqual(data["passage"]["exposed"],2)
        self.assertEqual(data["areas"]["world"]["gap_days"],0)
        for invalid in (
            lambda v:v["passage"].clear(),
            lambda v:v["passage"].append(v["passage"][0]),
            lambda v:v["passage"][0].update(sent=61),
            lambda v:v["passage"][0].update(carry=1),
            lambda v:v["passage"][0].update(destination="suzhou"),
            lambda v:v["regions"]["nanjing"].update(opened=3)):
            def broken(v):
                party(v)
                if v["day"]==61: invalid(v)
            with self.assertRaises(ValueError): read(0,broken)

    def test_hits_require_cause_window_and_unit(self):
        for mutation in (
            lambda v:v["evidence"]["climate"].update(rem=1),
            lambda v:v["hits"].update(credit=0),
            lambda v:v["evidence"]["credit"].append(v["evidence"]["credit"][0]),
            lambda v:v["evidence"]["migration"].update(after=1),
            lambda v:v["evidence"]["office"][0].update(arrived=70),
            lambda v:v["evidence"]["office"].append(v["evidence"]["office"][0])):
            with self.assertRaises(ValueError):
                read(15,lambda v:mutation(v) if v["day"]==60 else None)
        with self.assertRaises(ValueError):
            read(16,lambda v:v.update(hits=row(15,60)["hits"],evidence=row(15,60)["evidence"])
                 if v["day"]==60 else None)
        def inactive(v):
            v["evidence"]["office"]=[]
            v["hits"]["office"]=0
            v["events"]["released"]=[]
        report=study.compare({**self.arms,8:read(8,inactive)})
        self.assertFalse(report["activated"])
        self.assertIn("office",report["unexposed"]["8"])
