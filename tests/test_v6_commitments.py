import csv
from pathlib import Path
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'tools'))
import v6_commitments as audit


SAMPLE = '''
using Wallet = MingMo.Core.Account;
namespace MingMo.Core {
    public class Account { public long Silver; }
    class Quote { public long Silver; }
    class FlowProposal { public int Amount; }
    namespace Continuity { public struct Commitment { } }
    class World {
        void Debit(Wallet a) { a.Silver -= 2; }
        void Debit(Quote q) { q.Silver -= 2; }
        void Plan(Wallet b) {
            // b.Silver--;
            var note = "b.Silver -= 2;";
            var q = new Quote { Silver = b.Silver };
            Debit(q);
            Debit(b);
            var proposal = new FlowProposal { Amount = 3 };
            var mandate = new Continuity.Commitment();
        }
        void Run(Wallet b) {
            Plan(b);
        }
    }
}
'''


class CommitmentTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.tool = audit.build()

    def setUp(self):
        root = tempfile.TemporaryDirectory()
        self.addCleanup(root.cleanup)
        self.path = Path(root.name)
        self.source = self.path / "sub" / "试算.cs"
        self.source.parent.mkdir()
        self.review = self.path / "review.csv"

    def scan(self, sample):
        self.source.write_text(sample, encoding="utf-8")
        return audit.scan(self.tool, self.path)

    def test_semantic_writes_and_calls(self):
        for directory in ("bin", "obj"):
            ignored = self.source.parent / directory
            ignored.mkdir()
            (ignored / "bad.cs").write_text("broken")
        rows = self.scan(SAMPLE)
        self.assertCountEqual(["write", "call", "call", "create", "create"], [r[0] for r in rows])
        self.assertEqual(rows.keys(), self.scan(SAMPLE.replace("a.Silver", "\n a /* x */ . Silver")).keys())
        changes = self.scan(SAMPLE.replace("Debit(b);", """
            Debit(b); Debit(b); System.Action<Wallet> f = Debit;
            var account = new Wallet { Silver = 2 };
            var alias = account;
            void Charge(Wallet target) { target.Silver--; }
            Charge(alias);
            alias.Silver += 10; alias.Silver += 10;
#if NETSTANDARD2_1 && RELEASE
            ++alias.Silver;
            (alias.Silver, q.Silver) = (0, 0);
#endif
        """))
        self.assertEqual(7, sum(len(v) for k, v in changes.items() if k[0] == "write"))
        self.assertTrue(any(k[0] == "write" and len(v) == 2 for k, v in changes.items()))
        self.assertEqual(4, sum(len(v) for k, v in changes.items() if k[0] == "call"))
        self.assertIn("reference", {k[0] for k in changes})

    def test_invalid_or_escaping_reference_stops_scan(self):
        for code in ("ref long x = ref a.Silver; x++;", "a.Missing = 1;"):
            with self.subTest(code=code), self.assertRaises(ValueError):
                self.scan(SAMPLE.replace("a.Silver -= 2;", code))

    def test_review_diff_and_multiplicity(self):
        site = ("write", "World.cs", "World.Pay()", "a.Silver -= 2")
        review = {site: (1, "new", "employer")}
        with self.review.open("w", encoding="utf-8", newline="") as stream:
            writer = csv.writer(stream)
            writer.writerow(audit.HEADER)
            writer.writerow((*site, *review[site]))
        self.assertEqual(review, audit.read_review(self.review))
        self.assertFalse(audit.changes(review, {site: [305]}))
        for current in ({}, {site: [305, 305]}, {(*site[:3], "a.Silver -= 3"): [305]}):
            self.assertTrue(audit.changes(review, current))
        for values in ((1, "new", ""), (1, "unreviewed", "buyer"), (0, "old", "buyer"), review[site]):
            with self.review.open("w", encoding="utf-8", newline="") as stream:
                writer = csv.writer(stream)
                writer.writerow(audit.HEADER)
                writer.writerow((*site, *values))
                if values == review[site]:
                    writer.writerow((*site, *values))
            with self.assertRaises(ValueError):
                audit.read_review(self.review)
