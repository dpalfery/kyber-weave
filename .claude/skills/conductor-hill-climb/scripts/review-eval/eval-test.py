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


def finished(findings=0, blocks=""):
    return f"```text\nSTATUS: REVIEW_DONE\nFINDINGS: {findings}\n```\n{blocks}"


class Completion(Case):
    def launch(self, exit_code):
        def fake(command, stdout, **_):
            stdout.write(json.dumps({"type": "assistant.message", "data": {"content": "partial"}}) + "\n")
            return subprocess.CompletedProcess(command, exit_code)

        out = self.work / "runs/plain-a-1"
        out.mkdir(parents=True)
        with mock.patch.object(review_eval.subprocess, "run", fake):
            self.quietly(review_eval.launch, out, "review", "prompt", self.work, self.work, False)
        return out

    def test_a_failed_launch_is_not_used_and_not_counted(self):
        with self.assertRaises(SystemExit):
            self.launch(1)
        out = self.work / "runs/plain-a-1"
        self.put("runs/plain-a-1/review.md", "an earlier turn\n")
        self.assertIn("FAILED", review_eval.unfinished(out))

    def test_a_finished_launch_is_counted(self):
        self.assertIsNone(review_eval.unfinished(self.launch(0)))

    def test_the_judging_steps_are_complete_on_their_own_reply(self):
        for kind in ("second", "verify"):
            self.put(f"runs/{kind}-a-1/{kind}.md", "F001 | keep\n")
            self.assertIsNone(review_eval.unfinished(self.work / f"runs/{kind}-a-1"))

    def test_an_empty_reply_is_incomplete(self):
        self.put("runs/plain-a-1/review.md", "\n")
        self.assertEqual(review_eval.unfinished(self.work / "runs/plain-a-1"), "INCOMPLETE")

    def test_a_reviewer_that_reports_failure_is_not_counted(self):
        self.put("runs/v2-a-1/review.md", "STATUS: REVIEW_FAILED\ncannot read the pack\n")
        self.assertEqual(review_eval.unfinished(self.work / "runs/v2-a-1"), "INCOMPLETE")

    def test_a_finding_count_that_disagrees_is_not_counted(self):
        self.put("runs/v2-a-1/review.md", finished(2, "- id: one\n  severity: minor\n"))
        self.assertEqual(review_eval.unfinished(self.work / "runs/v2-a-1"), "INCOMPLETE")

    def test_serious_findings_need_verdicts(self):
        self.put("runs/v2-a-1/review.md", finished(1, "- id: one\n  severity: major\n"))
        self.put("runs/v2-a-1/verify.md", "looks fine to me\n")
        self.assertEqual(review_eval.unfinished(self.work / "runs/v2-a-1"), "INCOMPLETE")
        self.put("runs/v2-a-1/verify.md", "- id: one\n  verdict: refuted\n")
        self.assertIsNone(review_eval.unfinished(self.work / "runs/v2-a-1"))


class Replies(Case):
    def case(self):
        self.put("cases/a/pack/request.md", "do it\n")

    def test_the_form_the_prompts_ask_for_is_the_form_the_parsers_read(self):
        for name in ("plain.md", "skeptic-task.md"):
            example = next(line for line in (review_eval.HERE / name).read_text().splitlines() if line.startswith("- **"))
            reply = self.put("reply.md", example)
            self.assertEqual(len(review_eval.findings_in(reply, review_eval.SEVERITY_FIRST)), 1, name)
            self.assertEqual(review_eval.findings_in(reply, review_eval.PLACE_APART)[0][1], "path/File.cs:12", name)

    def test_a_reply_that_cannot_be_read_stops_the_run(self):
        self.case()
        self.put("runs/skeptic-a-1/review.md", "| path/File.cs:12 | major | wrong |\n")
        with self.assertRaises(SystemExit):
            review_eval.run("second", "a")
        self.assertFalse((self.work / "runs/second-a-1").exists())

    def test_nothing_to_report_is_a_finished_judging_run(self):
        self.case()
        self.put("runs/skeptic-a-1/review.md", "No findings.\n")
        review_eval.run("second", "a")
        self.assertIsNone(review_eval.unfinished(self.work / "runs/second-a-1"))

    def test_a_refuted_report_stays_refuted_in_any_case(self):
        self.put("tree/f.cs", "var x = 1;\n")
        pack = self.work / "out/pack"
        pack.mkdir(parents=True)
        replies = {"check": "C001 | BROKEN | f.cs:1 | `var x = 1;` | wrong", "confirm": "F001 | Refuted | f.cs:1 | `var x = 1;` | fine"}
        with mock.patch.object(review_eval, "in_batches", lambda out, step, *a, **k: replies[step]):
            self.quietly(review_eval.checking, self.work / "out", self.work / "tree", pack, ["C001 | B01 | f.cs:1 | x | y"])
        self.assertEqual((self.work / "out/review.md").read_text().strip(), "")

    def merged(self, lines, reply):
        out = self.work / "out"
        (out / "pack").mkdir(parents=True)
        with mock.patch.object(review_eval, "launch", return_value=reply):
            self.quietly(review_eval.merge, out, self.work, out / "pack", lines)
        return (out / "review.md").read_text() + (out / "notes.md").read_text()

    def test_any_number_of_a_joined_line_names_it(self):
        lines = ["- **Major — `a`** (F002, F019): one", "- **Major — `b`** (F003): two"]
        text = self.merged(lines, "F019 F003 | Major | f.cs:1 | both")
        self.assertEqual(text.strip(), "- **Major — `f.cs:1`** (F002, F019, F003): both")

    def test_an_unknown_severity_keeps_the_findings_as_they_were(self):
        lines = ["- **Minor — `a`** (F001): one", "- **Minor — `b`** (F002): two"]
        text = self.merged(lines, "F001 F002 | Moderate | f.cs:1 | both")
        self.assertEqual(text.strip().splitlines(), lines)


if __name__ == "__main__":
    unittest.main()
