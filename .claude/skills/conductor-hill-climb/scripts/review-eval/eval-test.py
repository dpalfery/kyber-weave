#!/usr/bin/env python3
"""Tests for the review evaluation scripts. Run: python3 eval-test.py

No test starts an agent or a scanner: every outside program is replaced.
"""
import io, json, os, pathlib, subprocess, sys, tempfile, unittest
from contextlib import redirect_stdout
from unittest import mock

WORK = pathlib.Path(tempfile.mkdtemp()).resolve()
os.environ["KW_REVIEW_EVAL"] = str(WORK)
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))

import front
import review_eval


def usage(nano):
    return json.dumps({"type": "session.usage_checkpoint", "data": {"totalNanoAiu": nano}})


class Case(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.work = pathlib.Path(temp.name).resolve()
        patch = mock.patch.object(review_eval, "WORK", self.work)
        patch.start()
        self.addCleanup(patch.stop)

    def put(self, name, text):
        path = self.work / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text)
        return path

    def quietly(self, call, *args):
        out = io.StringIO()
        with redirect_stdout(out):
            call(*args)
        return out.getvalue()


class Cost(Case):
    def test_log_lines_of_another_shape_are_skipped(self):
        log = self.put("runs/a/review.jsonl", "\n".join(["42", "[]", '{"type": "session.usage_checkpoint", "data": "x"}', usage(2e9)]))
        self.assertEqual(review_eval.cost(log), 2.0)

    def test_a_log_without_a_usage_figure_is_unknown_not_free(self):
        log = self.put("runs/a/review.jsonl", '{"type": "other"}\n')
        self.assertIsNone(review_eval.cost(log))
        self.assertEqual(review_eval.spent(), review_eval.RESERVE)

    def test_a_running_log_is_not_charged_twice(self):
        self.put("runs/a/review.jsonl", '{"type": "other"}\n')
        self.put("runs/a-review.running", "")
        self.assertEqual(review_eval.spent(), 0)

    def test_the_budget_check_reads_the_history_once(self):
        with mock.patch.object(review_eval, "spent", return_value=0.0) as spent:
            review_eval.reserve_budget("a-review")
        self.assertEqual(spent.call_count, 1)

    def test_report_sums_before_rounding(self):
        self.put("runs/plain-a-1/review.md", "No findings.\n")
        for step in ["review", *[f"step{n}" for n in range(39)]]:
            self.put(f"runs/plain-a-1/{step}.jsonl", usage(0.04e9))
        self.assertIn("total 1.6", self.quietly(review_eval.report))


if __name__ == "__main__":
    unittest.main()
