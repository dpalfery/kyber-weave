#!/usr/bin/env python3
"""Tests for the review evaluation scripts. Run: python3 eval-test.py

No test starts an agent or a scanner: every outside program is replaced.
"""
import io, json, os, pathlib, re, shutil, subprocess, sys, tempfile, unittest
from contextlib import redirect_stdout
from unittest import mock

WORK = pathlib.Path(tempfile.mkdtemp()).resolve()
os.environ["KW_REVIEW_EVAL"] = str(WORK)
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))

import front
import review_eval
import skeptic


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

    def case(self):
        """A case as "prepare" leaves it: the code and what the reviewer is given."""
        self.put("cases/a/pack/request.md", "do it\n")
        (self.work / "cases/a/tree").mkdir(exist_ok=True)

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

    def test_a_figure_that_is_no_amount_is_unknown(self):
        for figure in ("true", "NaN", "Infinity", "-5"):
            log = self.put("runs/a/review.jsonl", usage(0).replace("0}", figure + "}"))
            self.assertIsNone(review_eval.cost(log), figure)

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
    def launch(self, exit_code, content="partial"):
        def fake(command, stdout, **_):
            stdout.write(json.dumps({"type": "assistant.message", "data": {"content": content}}) + "\n")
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

    def test_effort_and_cap_reach_copilot_only_when_set(self):
        for effort, cap, wanted in ((None, None, []), ("max", "500", ["--reasoning-effort", "max", "--max-ai-credits", "500"])):
            sent = []

            def fake(command, **_):
                sent.extend(command)
                return subprocess.CompletedProcess(command, 0)

            out = self.work / f"runs/plain-{effort}-1"
            out.mkdir(parents=True)
            with mock.patch.object(review_eval.subprocess, "run", fake), mock.patch.multiple(review_eval, EFFORT=effort, CAP=cap):
                self.quietly(review_eval.launch, out, "review", "prompt", self.work, self.work, False)
            start = sent.index("--model") + 2
            self.assertEqual(sent[start:sent.index("--available-tools")], wanted)

    def test_a_pass_gets_the_whole_skill_and_only_its_own_part(self):
        self.case()
        self.put("cases/a/pack/diff.patch", patch_for("a.cs", ["x"]))
        prompts = {}
        with mock.patch.object(review_eval, "launch", side_effect=lambda out, step, prompt, *_, **__: prompts.update({out.name: prompt})):
            for kind in ("skeptic", *review_eval.PASSES):
                review_eval.run(kind, "a")
        heading = {"code": "# Your part: the code", "tests": "# Your part: the tests", "docs": "# Your part: the documents"}
        for kind in ("skeptic", *review_eval.PASSES):
            prompt = prompts[f"{kind}-a-1"]
            self.assertIn("WHO WROTE THIS CODE", prompt)
            self.assertEqual([k for k, h in heading.items() if h in prompt], [kind] if kind in heading else [])

    def test_a_reply_that_is_not_text_is_no_reply(self):
        self.assertEqual(review_eval.unfinished(self.launch(0, content=42)), "INCOMPLETE")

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

    def test_a_severity_in_capitals_is_as_serious(self):
        self.put("runs/v2-a-1/review.md", finished(1, "- id: one\n  severity: Major\n"))
        self.assertEqual(review_eval.unfinished(self.work / "runs/v2-a-1"), "INCOMPLETE")

    def test_an_id_used_twice_cannot_hide_a_finding(self):
        self.put("runs/v2-a-1/review.md", finished(1, "- id: one\n  severity: major\n- id: one\n  severity: minor\n"))
        self.assertEqual(review_eval.unfinished(self.work / "runs/v2-a-1"), "INCOMPLETE")

    def test_each_serious_finding_needs_its_own_verdict(self):
        self.put("runs/v2-a-1/review.md", finished(2, "- id: one\n  severity: major\n- id: two\n  severity: critical\n"))
        self.put("runs/v2-a-1/verify.md", "- id: one\n  verdict: confirmed\n- id: one\n  verdict: confirmed\n")
        self.assertEqual(review_eval.unfinished(self.work / "runs/v2-a-1"), "INCOMPLETE")

    def test_serious_findings_need_verdicts(self):
        self.put("runs/v2-a-1/review.md", finished(1, "- id: one\n  severity: major\n"))
        self.put("runs/v2-a-1/verify.md", "looks fine to me\n")
        self.assertEqual(review_eval.unfinished(self.work / "runs/v2-a-1"), "INCOMPLETE")
        self.put("runs/v2-a-1/verify.md", "- id: one\n  verdict: refuted\n")
        self.assertIsNone(review_eval.unfinished(self.work / "runs/v2-a-1"))


class Replies(Case):
    def test_the_form_the_prompts_ask_for_is_the_form_the_parsers_read(self):
        for name in ("plain.md", "skeptic-task.md"):
            example = next(line for line in (review_eval.HERE / name).read_text().splitlines() if line.startswith("- **"))
            reply = self.put("reply.md", example)
            self.assertEqual(len(review_eval.findings_in(reply, review_eval.SEVERITY_FIRST)), 1, name)
            self.assertEqual(review_eval.findings_in(reply, review_eval.PLACE_APART)[0][1], "path/File.cs:12", name)

    def test_findings_after_the_checked_against_heading_are_read(self):
        reply = self.put("reply.md", "CHECKED AGAINST\nthe plan\nTEST GAPS\n- **Minor** — `a.cs:1`: untested\n")
        self.assertEqual(len(review_eval.findings_in(reply, review_eval.SEVERITY_FIRST)), 1)

    def test_a_missing_reply_is_named(self):
        self.case()
        with self.assertRaisesRegex(SystemExit, "skeptic-a-1"):
            review_eval.run("second", "a")

    def test_an_unknown_severity_from_the_confirm_step_is_not_taken(self):
        self.put("tree/f.cs", "var x = 1;\n")
        pack = self.work / "out/pack"
        pack.mkdir(parents=True)
        replies = {"check": "C001 | BROKEN | f.cs:1 | `var x = 1;` | wrong", "confirm": "F001 | real | Blocker | f.cs:1 | bad"}
        with mock.patch.object(review_eval, "in_batches", lambda out, step, *a, **k: replies[step]):
            self.quietly(review_eval.checking, self.work / "out", self.work / "tree", pack, ["C001 | B01 | f.cs:1 | x | y"])
        self.assertIn("**Major — `f.cs:1`** (F001, C001) (not confirmed)", (self.work / "out/review.md").read_text())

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

    def test_merge_numbers_written_without_zeros_are_the_same_numbers(self):
        lines = ["- **Major — `a`** (F001): one", "- **Major — `b`** (F002): two"]
        text = self.merged(lines, "F1 F2 | Major | f.cs:1 | both")
        self.assertEqual(text.strip(), "- **Major — `f.cs:1`** (F001, F002): both")

    def test_an_unknown_severity_keeps_the_findings_as_they_were(self):
        lines = ["- **Minor — `a`** (F001): one", "- **Minor — `b`** (F002): two"]
        text = self.merged(lines, "F001 F002 | Moderate | f.cs:1 | both")
        self.assertEqual(text.strip().splitlines(), lines)


class Inputs(Case):
    def cases(self, *entries):
        path = self.put("cases.json", json.dumps({"cases": list(entries)}))
        patch = mock.patch.object(review_eval, "CASE_FILE", path)
        patch.start()
        self.addCleanup(patch.stop)

    def entry(self, **changes):
        return {"id": "one", "repo": "kw", "base": "b", "head": "h", "request": "first-commit", **changes}

    def test_a_usable_case_loads(self):
        self.cases(self.entry())
        self.assertEqual(list(review_eval.load_cases()), ["one"])

    def test_a_case_that_could_leave_the_work_folder_or_hide_another_is_refused(self):
        for entries in ([self.entry(id="../../victim")], [self.entry(id="/tmp/victim")], [self.entry(repo="../kw")], [self.entry(), self.entry()], [{"id": "one"}]):
            self.cases(*entries)
            with self.assertRaises(SystemExit, msg=entries):
                review_eval.load_cases()

    def test_a_bad_case_file_does_not_stop_the_report(self):
        (self.work / "runs").mkdir()
        self.cases({})
        self.quietly(review_eval.report)

    def test_only_the_repositories_of_the_chosen_cases_are_cloned(self):
        self.cases(self.entry(), self.entry(id="two", repo="demo"))
        with mock.patch.object(review_eval, "git", return_value="") as git:
            self.quietly(review_eval.prepare, "one")
        self.assertEqual([call.args[0] for call in git.call_args_list if "clone" in call.args], [review_eval.REPOS["kw"]])

    def test_an_unknown_kind_starts_nothing(self):
        with mock.patch.object(review_eval, "launch") as launch, self.assertRaises(SystemExit):
            review_eval.run("plian", "a")
        launch.assert_not_called()

    def test_runs_that_need_saved_checks_stop_without_them(self):
        self.case()
        for kind in ("replay", "single", "loop"):
            with self.assertRaises(SystemExit, msg=kind):
                review_eval.run(kind, "a")
            self.assertFalse((self.work / f"runs/{kind}-a-1").exists())

    def test_replay_checks_what_the_listed_run_saved(self):
        self.case()
        self.put("runs/listed-a-1/pack/check-1.md", "C001 | B01 | f:1 | x | y\n")
        with mock.patch.object(review_eval, "checking") as checking:
            review_eval.run("replay", "a")
        self.assertEqual(checking.call_args[0][3], ["C001 | B01 | f:1 | x | y"])

    def test_a_broken_scan_is_named(self):
        hit = {"tool": "t", "rule": "r", "file": "f", "line": "12", "message": "m"}
        for text in ('{"hits": [', '{"hits": [{}], "failed": {}}', "[]", json.dumps({"hits": [hit], "failed": {}})):
            self.put("scans/a.json", text)
            with self.assertRaisesRegex(SystemExit, "a.json", msg=text):
                review_eval.scan_of("a")


def patch_for(path, rows, header="+++ b/{}", new=False):
    """A one-file diff that adds the rows."""
    return "\n".join([f"diff --git a/{path} b/{path}", *(["new file mode 100644"] if new else []), "--- /dev/null",
                      header.format(path), f"@@ -0,0 +1,{len(rows)} @@", *[f"+{row}" for row in rows]]) + "\n"


QUOTED = 'diff --git "a/src/caf\\303\\251.cs" "b/src/caf\\303\\251.cs"\n--- "a/src/caf\\303\\251.cs"\n+++ "b/src/caf\\303\\251.cs"\n@@ -1 +1 @@\n-old\n+catch\n'


class Paths(Case):
    def test_a_quoted_path_is_read(self):
        self.assertEqual(front.added_lines(QUOTED), {"src/caf\u00e9.cs": {1}})
        self.assertIn("src/caf\u00e9.cs", [check[0] for check in front.ready_checks(QUOTED, [])])
        self.assertEqual([block[0] for block in review_eval.blocks_of(QUOTED)], ["src/caf\u00e9.cs"])

    def test_a_deleted_file_is_listed(self):
        diff = "diff --git a/a.cs b/a.cs\ndeleted file mode 100644\n--- a/a.cs\n+++ /dev/null\n@@ -1,2 +0,0 @@\n-one\n-two\n"
        [(name, start, text)] = review_eval.blocks_of(diff)
        self.assertEqual((name, start, len(text)), ("a.cs", 0, 3))

    def test_a_missing_final_newline_does_not_move_the_line_numbers(self):
        diff = "--- a/a.cs\n+++ b/a.cs\n@@ -1 +1 @@\n-old\n\\ No newline at end of file\n+new\n"
        [(_, _, text)] = review_eval.blocks_of(diff)
        self.assertEqual(text[-1], "    1 +new")

    def test_the_tab_after_a_name_with_spaces_is_not_part_of_it(self):
        self.assertEqual(list(front.added_lines(patch_for("a b.cs", ["x"], header="+++ b/{}\t"))), ["a b.cs"])

    def test_a_hunk_with_no_file_header_is_passed_over(self):
        self.assertEqual(front.ready_checks("@@ -0,0 +1 @@\n+catch\n", []), [])

    def test_each_file_of_a_plain_patch_is_read(self):
        one = "--- src/a.cs\n+++ src/a.cs\n@@ -1 +1 @@\n--- old\n+catch\n"
        diff = one + one.replace("a.cs", "b.cs")
        self.assertEqual(front.added_lines(diff), {"src/a.cs": {1}, "src/b.cs": {1}})
        self.assertEqual([check[0] for check in front.ready_checks(diff, [])], ["src/a.cs", "src/b.cs"])

    def test_a_patch_without_git_headers_is_read(self):
        diff = "--- a/x.cs\n+++ b/x.cs\n@@ -1 +1 @@\n-a\n+catch\n"
        self.assertEqual([check[0] for check in front.ready_checks(diff, [])], ["x.cs"])


class Selection(Case):
    def checks(self, path, *rows):
        return [(check[1], check[2]) for check in front.ready_checks(patch_for(path, rows), [])]

    def triggered(self, identifier, path, row):
        wanted = next(t["check"] for t in front.TRIGGERS if t["id"] == identifier)
        return wanted in [text for _, text in self.checks(path, row)]

    def test_a_silenced_warning_in_a_comment_is_checked(self):
        for row in ("// eslint-disable-next-line", "  // @ts-ignore", "/* eslint-disable */"):
            self.assertTrue(self.triggered("silenced", "a.ts", row), row)
        self.assertFalse(self.triggered("catch", "a.ts", "// catch nothing"))

    def test_an_unchanged_line_raises_no_check(self):
        diff = "diff --git a/a.cs b/a.cs\n--- a/a.cs\n+++ b/a.cs\n@@ -1,3 +1,2 @@\n // slopwatch-ignore SW001\n-// slopwatch-ignore SW002\n+var x = 1;\n"
        self.assertEqual(front.ready_checks(diff, []), [])

    def test_an_extension_in_capitals_is_still_code(self):
        self.assertTrue(self.triggered("catch", "Program.CS", "catch {}"))
        with mock.patch.object(front, "resharper", return_value=iter([])) as tool, mock.patch.object(front, "slopwatch", return_value=iter([])) as other:
            tool.__name__, other.__name__ = "resharper", "slopwatch"
            front.collect(self.work, patch_for("Program.CS", ["x"]))
        tool.assert_called_once()

    def test_sql_in_any_case_is_checked_and_linq_is_not_sql(self):
        self.assertTrue(self.triggered("sql-read", "a.cs", 'var q = "select id from t order by id";'))
        self.assertTrue(self.triggered("sql-write", "a.cs", '"insert into t values (1)"'))
        self.assertTrue(self.triggered("sql-delete", "a.cs", '"delete from t"'))
        self.assertTrue(self.triggered("sql-delete", "a.cs", '"truncate orders;"'))
        self.assertFalse(self.triggered("sql-delete", "a.cs", "var UNTRUNCATED = 1;"))
        self.assertFalse(self.triggered("sql-read", "a.cs", "var ids = rows.Select(r => r.Id);"))

    def test_a_folder_that_only_starts_alike_is_not_the_solutions(self):
        self.put("src/server/A.sln", "")
        self.assertEqual(front.solutions(self.work, ["src/server2/Foo.cs"]), {})

    def test_a_solution_owns_only_what_is_under_its_folder_or_its_tests(self):
        self.put("src/server/A.sln", "")
        self.put("src/server2/B.sln", "")
        owned = front.solutions(self.work, ["src/server2/Foo.cs", "src/server.tests/T.cs"])
        self.assertEqual({k.name: v for k, v in owned.items()}, {"B.sln": ["src/server2/Foo.cs"], "A.sln": ["src/server.tests/T.cs"]})

    def test_a_manifest_with_no_dependencies_does_not_stop_the_questions(self):
        self.put("package.json", '{"dependencies": null, "devDependencies": {"svelte": "5"}}')
        self.assertIn("svelte", front.questions(self.work, ["src/routes/+page.ts"]))

    def test_a_migration_gets_the_sql_questions(self):
        self.assertIn("sql", front.questions(self.work, ["src/Migrations/20260101_AddOrders.cs"]))

    def test_a_svelte_runes_module_gets_the_svelte_questions(self):
        self.put("package.json", '{"dependencies": {"svelte": "5"}}')
        self.assertIn("svelte", front.questions(self.work, ["src/lib/state.svelte.js"]))

    def test_a_change_that_only_deletes_still_gets_the_general_questions(self):
        self.assertIn("often-missed", front.questions(self.work, []))

    def test_a_review_gets_every_section_of_the_rules(self):
        rules = "# Review guidance\n## Ground rules\nx\n### 4. Unbounded work\ny\n## Severity overrides\nz\n"
        with mock.patch.object(review_eval, "git", return_value=rules):
            self.assertEqual(review_eval.rules_for(self.work, "base"), rules)

    def test_a_table_that_matches_nothing_still_filters(self):
        text = "## Ground rules\nx\n### 2. Other\ny\n### By technology\n| Technology | Files | Take these sections |\n|---|---|---|\n| csharp | `*.cs` | 2 |\n"
        rules, names = front.repository_rules(text, ["a.md"])
        self.assertEqual((names, "### 2. Other" in rules), ([], False))


class Tools(Case):
    def test_a_scanner_named_without_its_folder_is_not_run(self):
        for name in ("", "slop-scan.js"):
            with mock.patch.object(front, "SLOP_SCAN", name), mock.patch.object(front.subprocess, "run") as run:
                found = front.collect(self.work, patch_for("a.ts", ["x"]))
            run.assert_not_called()
            self.assertIn("KW_SLOP_SCAN", found["failed"]["slop_scan"])

    def analysed(self, *results):
        """What the C# analyzer's report turns into, for a change that adds line 1 of "My File.cs"."""
        self.put("A.sln", "")

        def fake(command, **_):
            out = next(arg[3:] for arg in command if arg.startswith("-o="))
            pathlib.Path(out).write_text(json.dumps({"runs": [{"results": list(results)}]}))
            return subprocess.CompletedProcess(command, 0, "", "")

        with mock.patch.object(front.subprocess, "run", fake):
            return list(front.resharper(self.work, ["My File.cs"]))

    def result(self, locations):
        return {"ruleId": "R", "level": "warning", "message": {"text": "m"}, "locations": locations}

    def test_a_percent_encoded_path_matches_the_file(self):
        where = {"physicalLocation": {"artifactLocation": {"uri": "My%20File.cs"}, "region": {"startLine": 1}}}
        self.assertEqual([hit[0].name for hit in self.analysed(self.result([where]))], ["My File.cs"])

    def test_a_file_in_no_solution_is_reported_as_not_inspected(self):
        self.put("src/a/A.sln", "")
        with mock.patch.object(front.subprocess, "run") as run, self.assertRaisesRegex(RuntimeError, "tools/X.cs"):
            list(front.resharper(self.work, ["tools/X.cs"]))
        run.assert_not_called()

    def test_a_result_with_no_location_is_passed_over(self):
        where = {"physicalLocation": {"artifactLocation": {"uri": "a.cs"}, "region": {"startLine": 1}}}
        others = [self.result([]), self.result([{"logicalLocations": []}]), self.result([{"physicalLocation": {"artifactLocation": {"uri": "a.cs"}}}])]
        self.assertEqual(len(self.analysed(*others, self.result([where]))), 1)


class Walk(Case):
    def change(self):
        return "".join(patch_for(name, ["x"]) for name in ("src/A.cs", "src/B.cs", "tests/ATests.cs", "docs/a.md", "src/app.lock"))

    def walked(self, reply, held=0):
        pack = self.put("runs/walk-kw-1-1/pack/diff.patch", self.change()).parent
        self.put("runs/walk-kw-1-1/pack/rules.md", "# Rules\n")
        sent = []

        def launch(out, step, prompt, *_, session, **__):
            sent.append((step, session, prompt))
            return reply(step, prompt)
        with mock.patch.object(review_eval, "launch", launch), mock.patch.object(review_eval, "session_tokens", return_value=(held, False)):
            self.quietly(review_eval.walking, pack.parent, self.work, pack)
        return pack.parent, sent

    def test_each_file_goes_to_its_own_questions_and_lock_files_to_none(self):
        parts = [(part, title) for part, title, *_ in review_eval.walk_items(self.change(), self.work)]
        self.assertEqual(parts, [("code", "src/A.cs"), ("code", "src/B.cs"), ("tests", "tests/ATests.cs"), ("docs", "docs/a.md")])
        for name, part in (("src/latest.cs", "code"), ("src/Contest.cs", "code"), ("dash/Store.Tests/Fake.cs", "tests"), ("ui/a.spec.ts", "tests"), ("scripts/eval-test.py", "tests")):
            self.assertEqual(review_eval.part_of(name), part, name)

    def test_a_large_change_is_cut_between_hunks_and_a_small_one_is_not(self):
        diff = patch_for("src/A.cs", ["x" * 60]) + "@@ -9 +9 @@\n+" + "y" * 60 + "\n"
        self.assertEqual(len(review_eval.walk_items(diff, self.work)), 1)
        with mock.patch.object(skeptic, "ITEM_TOKENS", 20):
            self.assertEqual([title for _, title, *_ in review_eval.walk_items(diff, self.work)], ["src/A.cs, part 1 of 2", "src/A.cs, part 2 of 2"])

    def test_a_change_is_handed_over_inside_its_file(self):
        self.put("src/A.cs", "\n".join(f"line {n}" for n in range(1, 1001)))
        diff = "diff --git a/src/A.cs b/src/A.cs\n--- a/src/A.cs\n+++ b/src/A.cs\n@@ -500,2 +500,2 @@\n line 500\n-old\n+line 501\n"
        rows = review_eval.walk_items(diff, self.work)[0][2].splitlines()
        self.assertEqual(rows[1:3], ["...", "   440 line 440"])
        at = rows.index("-      old")
        self.assertEqual(rows[at + 1], "+  501 line 501")
        self.assertNotIn("   600 line 600", rows)

    def test_a_new_session_hears_what_was_reported_before(self):
        _, sent = self.walked(lambda step, _: "- **Major** — `src/A.cs:1`: breaks" if step == "macro-1" else "Nothing found.", held=review_eval.WALK_TOKENS + 1)
        prompts = {step: prompt for step, _, prompt in sent}
        self.assertNotIn("`src/A.cs:1`: breaks", prompts["macro-1"])
        self.assertIn("`src/A.cs:1`: breaks", prompts["macro-2"])

    def test_instructions_are_sent_once_for_a_session(self):
        _, sent = self.walked(lambda *_: "Nothing found.")
        macro = [prompt for step, _, prompt in sent if step.startswith("macro")]
        self.assertEqual(len(macro), len(review_eval.MACRO))
        self.assertEqual([("How to work on an item" in prompt) for prompt in macro], [True, False, False, False])
        self.assertEqual(len({session for step, session, _ in sent if step.startswith("macro")}), 1)

    def test_a_full_session_is_replaced_and_the_new_one_gets_the_instructions(self):
        _, sent = self.walked(lambda *_: "Nothing found.", held=review_eval.WALK_TOKENS + 1)
        macro = [(step, "How to work on an item" in prompt) for step, _, prompt in sent if step.startswith("macro")]
        self.assertEqual(macro, [(f"macro-{n}", True) for n in range(1, 5)])

    def test_promises_reach_the_last_step_and_each_line_its_own_heading(self):
        answer = "- **Major** — `src/A.cs:1`: breaks\n- **Old minor** — `src/A.cs:2`: was there\n- **Not proven** — `src/A.cs:3`: maybe\n- **Promise** — `src/A.cs:4`: now throws"
        out, sent = self.walked(lambda step, _: "Nothing found." if step.startswith("macro") else answer)
        first = next(prompt for step, _, prompt in sent if step.startswith("macro"))
        self.assertIn("`src/A.cs:4`: now throws", first)
        review = (out / "review.md").read_text()
        self.assertLess(review.index("breaks"), review.index("# Old problems"))
        self.assertLess(review.index("# Old problems"), review.index("was there"))
        self.assertLess(review.index("# Not proven"), review.index("maybe"))
        self.assertNotIn("now throws", review)

    def test_an_answer_that_stays_unreadable_is_not_counted(self):
        out, _ = self.walked(lambda *_: "Looks fine to me.")
        self.assertIn("FAILED", review_eval.unfinished(out))

    def test_a_failed_launch_gives_the_item_to_a_new_session_once(self):
        seen = []

        def reply(step, _):
            seen.append(step)
            if step == "docs1-1":
                self.put("runs/walk-kw-1-1/docs1-1.failed", "x")
                sys.exit("no")
            return "Nothing found."
        out, _ = self.walked(reply)
        self.assertIn("docs1-2", seen)
        self.assertIsNone(review_eval.unfinished(out))


class Flow(Case):
    def sent(self, names, request="do it\n"):
        pack = self.put("runs/flow-kw-1-1/pack/diff.patch", "".join(patch_for(name, ["x"]) for name in names)).parent
        self.put("runs/flow-kw-1-1/pack/rules.md", "# Rules\n\n- Use `{x}`.\n")
        self.put("runs/flow-kw-1-1/pack/request.md", request)
        prompts, tools = {}, {}

        def launch(out, step, prompt, *_, docs=False, **__):
            prompts[step], tools[step] = prompt, docs
            return f"- **Major** — `src/{step}.cs:1`: breaks"
        with mock.patch.object(review_eval, "launch", launch), mock.patch.object(skeptic, "repeated", return_value=""):
            self.quietly(review_eval.flow, pack.parent, self.work, pack)
        return prompts, tools, (pack.parent / "review.md").read_text()

    def test_each_track_gets_its_files_its_question_and_its_tools(self):
        prompts, tools, review = self.sent(["src/A.cs", "src/B.cs", "tests/ATests.cs", "docs/a.md"])
        self.assertEqual(sorted(prompts), ["code1", "docs1", "plan1", "tests1"])
        self.assertIn("## src/B.cs", prompts["code1"])
        self.assertNotIn("ATests.cs", prompts["code1"])
        for step, prompt in prompts.items():
            self.assertIn(f"Your part is the {dict(docs='documents').get(step[:-1], step[:-1])}.", prompt)
            for name in re.findall(r"`((?:code|docs)_\w+)`", prompt):
                self.assertIn(name, tools[step])
        self.assertIn("`src/plan1.cs:1`: breaks", review)

    def test_the_documents_are_reviewed_when_the_change_has_none(self):
        self.assertIn("- `src/A.cs`", self.sent(["src/A.cs"])[0]["docs1"])

    def test_the_plan_track_gets_the_plans_the_change_edits_or_the_request_names(self):
        for name in ("docs/plans/p.md", "docs/plans/README.md", "docs/adr/0072-x.md", "docs/guide.md"):
            self.put(name, "x\n")
        plan = self.sent(["src/A.cs", "docs/plans/p.md", "docs/plans/README.md", "docs/guide.md"], "Amends ADR 0072.\n")[0]["plan1"]
        listed = plan.split("## The plans and decision records")[1].split("The changed files:")[0]
        self.assertEqual(re.findall(r"`(.+?)`", listed), ["docs/plans/p.md", "docs/adr/0072-x.md"])

    def test_only_repeats_on_a_changed_line_are_handed_over(self):
        place = lambda name, line: {"file": f"{self.work}/{name}", "startLine": line, "endLine": line}
        found = [{"message": "Same claim.", **place("docs/a.md", 1), "relatedLocations": [place("docs/b.md", 9)]},
                 {"message": "Far away.", **place("docs/a.md", 90), "relatedLocations": [place("docs/b.md", 1)]}]
        with mock.patch.object(review_eval.subprocess, "run", return_value=mock.Mock(stdout=json.dumps({"findings": found}))):
            told = skeptic.repeated(patch_for("docs/a.md", ["x"]), self.work)
        self.assertIn("- Same claim. `docs/a.md:1`, `docs/b.md:9`", told)
        self.assertNotIn("Far away", told)

    def test_a_short_file_with_very_long_lines_is_not_handed_over_whole(self):
        shown = review_eval.in_place(["x" * 5000] * 40, ["@@ -20,0 +20,1 @@\n+" + "x" * 5000 + "\n"], 1)
        self.assertEqual(shown.count("x" * 5000), 3)

    def test_a_long_list_is_cut_between_files(self):
        with mock.patch.object(skeptic, "ITEM_TOKENS", 10):
            self.assertEqual([len(some) for some in review_eval.lists_of([("a", "x" * 30), ("b", "x" * 10), ("c", "x" * 10)])], [2, 1])



class Team(Case):
    """The new version. Its script has its own tests, in .claude/kw-skeptic/skeptic-test.py."""

    def team(self, reply, leave=True):
        tree, pack = self.work / "cases/a/tree", self.work / "runs/team-a-1/pack"
        self.put("runs/team-a-1/pack/request.md", "do it\n")
        tree.mkdir(parents=True)
        calls = []

        def launch(out, step, prompt, *_, **named):
            calls.append((prompt, named))
            if leave:
                self.put("cases/a/tree/.agent_scratchpad/kw-skeptic/x/review.md", reply)
                self.said(tree / ".agent_scratchpad/kw-skeptic/x")
            return reply
        with mock.patch.object(review_eval, "launch", launch):
            review_eval.team(pack.parent, tree, pack, "abc123")
        return calls[0], pack.parent, tree

    def test_one_call_with_the_contract_starts_the_agent_with_every_tool_its_workers_need(self):
        (prompt, named), out, tree = self.team("STATUS: COMPLETE")
        self.assertEqual(prompt, f"repo: {tree}\nbase: abc123\nrequest: {out}/pack/request.md")
        self.assertEqual(named["agent"], "kw-skeptic")
        worker = (review_eval.CLAUDE / "agents/kw-skeptic-worker.md").read_text()
        for tool in named["docs"]:
            self.assertIn(f"mcp__kw-docs__{tool}, ", worker)
            self.assertRegex(worker, rf"kw-docs/{tool}[,\]]")

    def test_the_agents_come_from_this_checkout_and_find_the_script_there(self):
        self.team("STATUS: COMPLETE")
        text = (self.work / "home/agents/kw-skeptic.agent.md").read_text()
        place = re.search(r"The script is `([^`]+)`", text)[1]
        self.assertTrue(pathlib.Path(place).is_file(), place)

    def test_an_agent_that_starts_others_keeps_its_own_tools_and_cannot_push(self):
        out = self.put("runs/team-a-1/pack/request.md", "do it\n").parents[1]
        with mock.patch.object(review_eval.subprocess, "run", return_value=mock.Mock(returncode=0)) as run:
            self.quietly(lambda: review_eval.launch(out, "team", "go", self.work, out / "pack", agent="kw-skeptic", docs=["code_find_symbol_definition"]))
        command = run.call_args.args[0]
        self.assertEqual(command[command.index("--agent") + 1], "kw-skeptic")
        self.assertNotIn("--available-tools", command)
        self.assertIn("shell(git push)", command)
        self.assertEqual(list(json.loads(command[command.index("--additional-mcp-config") + 1])["mcpServers"]), ["kw-docs"])

    def test_what_the_workers_wrote_leaves_the_code_folder(self):
        _, out, tree = self.team("STATUS: COMPLETE")
        self.assertTrue((out / "work/x/review.md").is_file())
        self.assertFalse((tree / ".agent_scratchpad/kw-skeptic").exists())

    def stopped(self, launch):
        """A run whose temporary folder is its own, as (the run's folder, the code, what it said when it stopped)."""
        tree, pack = self.work / "cases/a/tree", self.work / "runs/team-a-1/pack"
        tree.mkdir(parents=True)
        (self.work / "tmp").mkdir(exist_ok=True)
        self.put("runs/team-a-1/pack/request.md", "do it\n")
        with mock.patch.object(tempfile, "tempdir", str(self.work / "tmp")), mock.patch.object(review_eval, "launch", launch):
            try:
                self.quietly(review_eval.team, pack.parent, tree, pack, "abc123")
            except SystemExit as stop:
                return pack.parent, tree, str(stop)
        return pack.parent, tree, None

    def said(self, *folders):
        """The log of a run whose script named these folders."""
        self.put("runs/team-a-1/team.jsonl", "".join(json.dumps({"output": f"work: {folder}\nstart: code1"}) + "\n" for folder in folders))

    def test_the_log_names_the_folders_of_its_own_run(self):
        for folder in ("/tmp/a b/20270101-1-x_y", "C:\\tmp\\new\\20270101-1-x_y", '/t/\u00e9 "q"/20270101-1-x_y'):
            for after in ("\nstart: code1 | /else/where", ".", ""):
                self.assertEqual(review_eval.own_folders(json.dumps({"output": f"work: {folder}{after}"})), {"20270101-1-x_y"}, folder + after)
        self.assertEqual(review_eval.own_folders(json.dumps({"output": "ls: /tmp/20270101-1-x_y"})), set())

    def test_what_the_workers_wrote_is_kept_when_the_run_stops_or_the_folder_is_outside_the_code(self):
        inside, outside = self.work / "cases/a/tree/.agent_scratchpad/kw-skeptic", self.work / "tmp"

        def launch(*_, **__):
            for folder in (inside / "mine", outside / "kw-skeptic-mine", outside / "kw-skeptic-of_another_run"):
                self.put(folder / "review.md", "x")
            self.said(inside / "mine", outside / "kw-skeptic-mine")
            sys.exit("copilot stopped")
        out, tree, why = self.stopped(launch)
        self.assertEqual(why, "copilot stopped")
        self.assertEqual(sorted(path.name for path in (out / "work").iterdir()), ["kw-skeptic-mine", "mine"])
        self.assertTrue((outside / "kw-skeptic-of_another_run/review.md").is_file())
        self.assertFalse(inside.exists())

    def test_a_folder_the_log_does_not_name_stays(self):
        inside = self.work / "cases/a/tree/.agent_scratchpad/kw-skeptic"

        def launch(*_, **__):
            self.put(inside / "of-another-run/review.md", "x")
            return "STATUS: COMPLETE"
        out, *_ = self.stopped(launch)
        self.assertTrue((inside / "of-another-run/review.md").is_file())
        self.assertFalse((out / "work").exists())

    def test_a_work_folder_that_cannot_be_moved_is_named_and_stops_nothing(self):
        inside, move = self.work / "cases/a/tree/.agent_scratchpad/kw-skeptic", shutil.move

        def launch(*_, **__):
            for name in ("one", "two", "three"):
                self.put(inside / name / "review.md", "x")
            self.said(inside / "one", inside / "two", inside / "three")
            return "STATUS: COMPLETE"

        def moved(place, goal):
            if place.name == "two":
                raise PermissionError("locked")
            return move(place, goal)
        with mock.patch.object(shutil, "move", moved), mock.patch("builtins.print") as said:
            out, _, why = self.stopped(launch)
        self.assertIsNone(why)
        self.assertEqual((out / "review.md").read_text(), "STATUS: COMPLETE\n")
        self.assertEqual(sorted(path.name for path in (out / "work").iterdir()), ["one", "three"])
        self.assertIn(f"{inside / 'two'} could not be moved: locked", " ".join(str(call.args[0]) for call in said.call_args_list))

    def test_a_run_says_what_is_wrong_with_its_name_or_number(self):
        with mock.patch.object(review_eval, "load_cases", return_value={"a": {"id": "a"}}):
            for kind in ("team", "listed"):
                with self.assertRaisesRegex(SystemExit, "no case b in"):
                    review_eval.run(kind, "b")
        self.put("runs/flow-a-1/review.md", "No findings.\n")
        with self.assertRaisesRegex(SystemExit, "flow-a-1: there is a run with this number"):
            review_eval.run("flow", "a", "1")
        with self.assertRaisesRegex(SystemExit, "cases/b: this case is not prepared"):
            review_eval.run("flow", "b")
        self.case()
        with self.assertRaisesRegex(SystemExit, "listed-a-1/review.md: no saved reply"):
            review_eval.run("remerge", "a")
        self.assertEqual([path.name for path in (self.work / "runs").iterdir()], ["flow-a-1"])

    def test_a_run_without_the_documentation_check_stops_before_it_costs_anything(self):
        pack = self.put("runs/flow-a-1/pack/diff.patch", patch_for("docs/a.md", ["x"])).parent
        for name in ("rules.md", "request.md"):
            self.put(f"runs/flow-a-1/pack/{name}", "x\n")
        said = lambda text: {"return_value": mock.Mock(stdout=text)}
        for result in ({"side_effect": FileNotFoundError("kyber-weave")}, said("[]"), said('{"findings": [1]}'), said("no JSON")):
            with mock.patch.object(skeptic.subprocess, "run", **result), mock.patch.object(review_eval, "launch") as launch:
                with self.assertRaisesRegex(SystemExit, "documentation check"):
                    review_eval.flow(pack.parent, self.work, pack)
            launch.assert_not_called()

    def test_a_review_that_is_not_complete_is_not_counted(self):
        _, out, _ = self.team("STATUS: INCOMPLETE \u2014 tests1")
        self.assertIn("FAILED", review_eval.unfinished(out))

    def test_settle_reads_the_findings_a_flow_run_saved(self):
        self.case()
        self.put("runs/flow-a-1/review.md", "- **Critical** \u2014 `src/A.cs:1`: a\n")
        with mock.patch.object(review_eval, "settle") as settle:
            review_eval.run("settle", "a")
        self.assertEqual(settle.call_args.args[3], [("Critical", "`src/A.cs:1`: a")])


class Coverage(Case):
    def test_a_run_with_an_unanswered_check_is_not_counted(self):
        out = self.work / "runs/listed-a-1"
        (out / "pack").mkdir(parents=True)
        with mock.patch.object(review_eval, "in_batches", return_value=""):
            self.quietly(review_eval.checking, out, self.work, out / "pack", ["C001 | B01 | f.cs:1 | x | y"])
        self.assertIn("unanswered", review_eval.unfinished(out))

    def test_a_run_with_an_unlisted_block_is_not_counted(self):
        out = self.work / "runs/listed-a-1"
        self.put("runs/listed-a-1/pack/diff.patch", patch_for("a.cs", ["x"]))
        case = {"id": "a", "repo": "kw", "base": "b", "head": "h"}
        with mock.patch.object(review_eval, "git", return_value=""), mock.patch.object(review_eval, "launch", return_value=""):
            self.quietly(review_eval.listing, out, self.work, out / "pack", case, {"hits": [], "failed": {}})
        self.assertIn("unlisted", review_eval.unfinished(out))

    def test_an_id_written_without_its_zeros_is_the_same_id(self):
        self.assertEqual(review_eval.block_entries("B1 | a.cs:1 | x\nB00 | - | y"), ["B01 | a.cs:1 | x", "B00 | - | y"])
        self.put("f.cs", "var x = 1;\n")
        self.assertEqual([a[0] for a in review_eval.answers(self.work, "C7 | holds | f.cs:1 | `var x = 1;` | fine")], ["C007"])

    def test_runs_built_on_a_listed_run_keep_its_gaps(self):
        self.case()
        self.put("runs/listed-a-1/pack/check-1.md", "C001 | B01 | f:1 | x | y\n")
        self.put("runs/listed-a-1/review.md", "- **Minor — `a`** (F001): one\n")
        for gap in ("unlisted.failed", "unanswered.failed"):
            self.put(f"runs/listed-a-1/{gap}", "B00\n")
        with mock.patch.object(review_eval, "checking"), mock.patch.object(review_eval, "merge"):
            review_eval.run("replay", "a")
            review_eval.run("remerge", "a")
        self.assertEqual([p.name for p in (self.work / "runs/replay-a-1").glob("*.failed")], ["unlisted.failed"])
        self.assertEqual(len(list((self.work / "runs/remerge-a-1").glob("*.failed"))), 2)


if __name__ == "__main__":
    unittest.main()
