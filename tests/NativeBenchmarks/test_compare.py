import unittest
from unittest.mock import patch

from compare import median_interval, paired_runs, summarize


class BenchmarkStatisticsTests(unittest.TestCase):
    def test_median_interval(self):
        self.assertIsNone(median_interval([1] * 5))
        self.assertEqual((0, 5), median_interval(range(6)))
        self.assertEqual((2, 9), median_interval(reversed(range(12))))

    def test_pairing_controls_for_slow_boots(self):
        base = [{"boot": value} for value in (10, 30, 50, 70, 80, 100)]
        current = [{"boot": value} for value in (5, 15, 25, 35, 80, 100)]
        result = summarize([base, current], "boot")
        self.assertEqual(-0.5, result["change"])
        self.assertEqual((-0.5, 0), result["interval"])
        self.assertEqual(60, result["base"]["median"])
        self.assertEqual(5, result["current"]["p10"])
        self.assertEqual(100, result["current"]["p90"])

    def test_single_pair_has_no_estimated_spread(self):
        result = summarize([[{"boot": 2}], [{"boot": 3}]], "boot")
        self.assertIsNone(result["current"]["sd"])
        self.assertIsNone(result["interval"])
        self.assertEqual(0.5, result["change"])

    def test_mismatched_pairs_are_rejected(self):
        with self.assertRaises(ValueError):
            summarize([[{"boot": 2}], []], "boot")


class PairedRunTests(unittest.TestCase):
    @patch("builtins.print")
    @patch("compare.measure", side_effect=[1, 2, 3, 4])
    def test_alternating_order_preserves_pairs(self, measure, _print):
        sides = ["base", "current"]
        values = paired_runs(sides, sides, "x64", None, 2, ["a", "b"])
        self.assertEqual([[1, 4], [2, 3]], values)
        calls = [(c.args[0], c.args[3], c.args[4]) for c in measure.call_args_list]
        self.assertEqual([
            ("base", "count-0", "a"), ("current", "count-0", "b"),
            ("current", "count-1", "b"), ("base", "count-1", "a"),
        ], calls)
