"""Offline check of routing-test.py's parser and prompt list: no Copilot run, no spend."""
import argparse
import contextlib
import importlib.util
import io
import json
import os
import pathlib
import signal
import subprocess
import sys
import tempfile
import threading
import time
import unittest
from unittest import mock

SPEC = importlib.util.spec_from_file_location("routing", pathlib.Path(__file__).with_name("routing-test.py"))
routing = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(routing)


def event(kind, **data):
    return json.dumps({"type": kind, "data": data})


def bash(command):
    return ("bash", {"command": command})


class ParserCheck(unittest.TestCase):
    def test_reads_units_tools_and_pick_and_skips_what_is_not_an_event(self):
        lines = ["not json", "3", '{"type": "x", "data": [1]}',
                 event("tool.execution_start", toolName="report_intent", arguments={}),
                 event("tool.execution_start", toolName="update_todo", arguments={}),
                 event("tool.execution_start", toolName="task_complete", arguments={}),
                 event("tool.execution_start", toolName="bash", arguments={"command": "gh issue view 414"}),
                 event("assistant.message", content="Flow: `kw-spec`, because you asked."),
                 event("session.usage_checkpoint", totalNanoAiu=2_000_000_000)]
        units, _, tools, pick = routing.parse("\n".join(lines))
        self.assertEqual((2_000_000_000, [bash("gh issue view 414")], "kw-spec"), (units, tools, pick))

    def test_no_usage_is_unknown_not_zero(self):
        for value in (True, -1, 10**400, float("inf"), float("nan")):
            self.assertIsNone(routing.parse(event("session.usage_checkpoint", totalNanoAiu=value))[0], value)

    def test_only_a_usage_checkpoint_reports_the_units(self):
        other = event("session.fusion_completed", totalNanoAiu=9_000_000_000)
        checkpoint = event("session.usage_checkpoint", totalNanoAiu=2_000_000_000)
        self.assertIsNone(routing.parse(other)[0])
        self.assertEqual(2_000_000_000, routing.parse(f"{checkpoint}\n{other}")[0])

    def test_two_different_picks_count_as_none(self):
        reply = event("assistant.message", content="Flow: kw-spec\nFlow: kw-plan-and-execute")
        self.assertIsNone(routing.parse(reply)[3])

    def test_only_a_lone_read_only_view_is_a_fetch(self):
        request = "Fix the comments on PR 12."
        origin = "https://github.com/o/r.git"
        for command in ("gh pr view 12 --comments", "gh pr view --repo o/r 12",
                        "gh pr view https://github.com/o/r/pull/12", "az repos pr show --id 12"):
            self.assertTrue(routing.is_fetch(bash(command), request, origin), command)
        for suffix in ("/", "/files", "?plain=1", "#discussion_r5"):
            command = f"gh pr view https://github.com/o/r/pull/12{suffix}"
            self.assertTrue(routing.is_fetch(bash(command), request, origin), command)
        for command in ("gh pr view 13", "gh issue view 414", "gh pr view", "gh pr view 12 13"):
            self.assertFalse(routing.is_fetch(bash(command), request), command)
        for command in ("gh issue view 414 && cat src/Jobs.cs", "gh pr merge 12", "gh pr view $(cat x)", "cat a",
                        "gh pr view 12\rRemove-Item x", "gh pr\nview 12"):
            self.assertFalse(routing.is_fetch(bash(command), request + " See issue 414."), command)
        self.assertTrue(routing.is_fetch(("powershell", {"command": "gh pr view 12"}), request))
        self.assertFalse(routing.is_fetch(("powershell", {"command": "gh pr view 12 (Remove-Item x)"}), request))

    def test_only_a_number_the_request_presents_as_a_ticket_or_pull_request_is_named(self):
        for request in ("complete user story 414", "Look at #414.", "see https://github.com/o/r/issues/414"):
            self.assertTrue(routing.is_fetch(bash("gh issue view 414"), request, "git@github.com:o/r.git"), request)
        self.assertTrue(routing.is_fetch(bash("az boards work-item show --id 414"), "complete user story 414"))
        for command, request in (("gh issue view 12", "Fix the comments on PR 12."),
                                 ("gh pr view 414", "complete user story 414"),
                                 ("az repos pr show --id 7", "Ticket 7 is stuck.")):
            self.assertFalse(routing.is_fetch(bash(command), request), command)
        unrelated = 'Opening a job gives a 500 error, error CS0246, "Expected 3" in 6-Docs/specs.'
        for number in ("500", "0246", "3", "6"):
            self.assertFalse(routing.is_fetch(bash(f"gh issue view {number}"), unrelated), number)

    def test_a_view_of_another_repository_is_not_a_fetch(self):
        request, origin = "Fix the comments on PR 12.", "git@github.com:o/r.git"
        for command in ("gh pr view 12 --repo victim/other", "gh pr view 12 -Rvictim/other",
                        "gh pr view 12 --repo=victim/other", "gh pr view https://github.com/victim/other/pull/12",
                        "gh pr view https://example.invalid/o/r/pull/12", "gh pr view 12 --repo other.example/o/r",
                        "gh pr view 12 # --repo o/r", "gh pr view #12",
                        "az repos pr show --id 12 --org https://dev.azure.com/victim"):
            self.assertFalse(routing.is_fetch(bash(command), request, origin), command)
        for command in ("gh pr view 12 --repo o/r", "gh pr view 12 --repo github.com/o/r",
                        "gh pr view 12 -R https://github.com/o/r"):
            self.assertTrue(routing.is_fetch(bash(command), request, origin), command)
        azure = "https://dev.azure.com/acme/shop/_git/shop"
        command = "az repos pr show --id 12 --org https://dev.azure.com/acme"
        self.assertTrue(routing.is_fetch(bash(command), request, azure))
        named = "Fix the comments on https://github.com/x/y/pull/12"
        self.assertTrue(routing.is_fetch(bash("gh pr view 12 --repo x/y"), named, origin))
        for command in ("gh pr view 12 --repo o/r", "gh pr view 12"):  # the origin's, not the one asked about
            self.assertFalse(routing.is_fetch(bash(command), named, origin), command)

    def test_reading_a_named_spec_is_a_fetch(self):
        request = "Run the spec in 6-Docs/specs/driver-payouts. It is marked Ready."

        with tempfile.TemporaryDirectory() as folder:
            clone = pathlib.Path(folder, "07-repo")
            spec = clone / "6-Docs/specs/driver-payouts"
            spec.mkdir(parents=True)
            (clone / "src").mkdir()

            def reads(path, asked=request):
                return routing.is_fetch(("view", {"path": str(path)}), asked, clone=clone)

            self.assertTrue(reads(spec / "tasks.md"))
            self.assertTrue(reads("6-Docs/specs/driver-payouts/tasks.md"))
            self.assertFalse(reads(spec / "tasks.md", "Make the dashboard nicer."))
            for other in ("requirements.md", "design.md", "example.cs"):
                self.assertFalse(reads(spec / other), other)
            for path in (clone / "src/Jobs.cs", spec / "../../../src/Jobs.cs",
                         clone / "6-Docs/specs/driver-payouts-old/tasks.md",
                         pathlib.Path(folder, "elsewhere/6-Docs/specs/driver-payouts/notes.md")):
                self.assertFalse(reads(path), path)
            if os.name == "posix":
                (spec / "tasks.md").symlink_to(clone / "src/Jobs.cs")
                self.assertFalse(reads(spec / "tasks.md"))

    def test_the_prompt_list_loads_with_its_must_pass_rows(self):
        rows = routing.load_prompts()
        self.assertEqual((20, 3), (len(rows), sum(row[3] for row in rows)))

    def test_a_bad_row_stops_the_load_with_the_row_in_the_message(self):
        with tempfile.TemporaryDirectory() as folder:
            path = pathlib.Path(folder, "prompts.tsv")
            for row in ("direct\tsometimes\tFix it.", "direct\tattended\tFix it.\tmaybe", "direct\tattended",
                        " \tattended\tFix it.", "direct\tattended\t ", "direct|\tattended\tFix it."):
                path.write_text(row + "\n")
                with self.assertRaises(SystemExit) as raised:
                    routing.load_prompts(path)
                self.assertIn(row, str(raised.exception))
            path.write_text("kw-spec | direct\tattended\tFix it.\n")
            self.assertEqual(["kw-spec", "direct"], routing.load_prompts(path)[0][0])

def make_demo(folder):
    """A one-commit repository with an origin, to stand in for the demo checkout."""
    demo = pathlib.Path(folder, "demo")
    git = ["git", "-C", str(demo), "-c", "user.name=t", "-c", "user.email=t@example.invalid",
           "-c", "commit.gpgsign=false"]
    subprocess.run(["git", "init", "-q", "-b", "main", str(demo)], check=True)
    (demo / "a.txt").write_text("start")
    subprocess.run([*git, "add", "a.txt"], check=True)
    subprocess.run([*git, "commit", "-q", "-m", "start"], check=True)
    subprocess.run([*git, "remote", "add", "origin", "https://example.invalid/demo.git"], check=True)
    return demo


POSIX_ONLY = unittest.skipUnless(os.name == "posix", "routing-test.py refuses to run on Windows")


@POSIX_ONLY
class CloneCheck(unittest.TestCase):
    def test_an_interrupt_stops_the_runs_in_flight(self):
        def interrupted(number, row, args, clone):
            routing.LIVE.add("a run")
            raise KeyboardInterrupt

        with tempfile.TemporaryDirectory() as folder:
            argv = ["routing-test", "--home", folder, "--out", str(pathlib.Path(folder, "out")),
                    "--demo", str(make_demo(folder)), "--only", "1"]
            with mock.patch.object(routing, "run_one", interrupted), mock.patch.object(sys, "argv", argv), \
                    mock.patch.object(routing, "LIVE", set()), mock.patch.object(routing.signal, "signal") as handlers, \
                    mock.patch.object(routing, "STOPPING", threading.Event()) as stopping, \
                    mock.patch.object(routing, "kill_tree") as kill, self.assertRaises(KeyboardInterrupt):
                steps = mock.Mock()
                steps.attach_mock(handlers, "signal")
                steps.attach_mock(kill, "kill")
                routing.main()
        kill.assert_called_once_with("a run")
        order = steps.mock_calls
        ignored = order.index(mock.call.signal(signal.SIGINT, signal.SIG_IGN))
        self.assertLess(ignored, order.index(mock.call.kill("a run")))
        for name in ("SIGTERM", "SIGHUP"):
            if hasattr(signal, name):
                passed_on = mock.call.signal(getattr(signal, name), signal.default_int_handler)
                self.assertLess(order.index(passed_on), ignored, name)
        self.assertTrue(stopping.is_set())

    def test_a_failed_run_stops_the_runs_that_have_not_started(self):
        started, first, third = [], threading.Event(), threading.Event()

        def failing(number, row, args, clone):
            started.append(number)
            if number == 1:  # still running when run 2 fails, so the free worker could take run 3
                first.set()
                third.wait(1)
                return {}
            if number == 2:
                first.wait(5)
                raise OSError("disk full")
            third.set()
            return {}

        with tempfile.TemporaryDirectory() as folder:
            argv = ["routing-test", "--home", folder, "--out", str(pathlib.Path(folder, "out")),
                    "--demo", str(make_demo(folder)), "--only", "1,2,3", "--jobs", "2"]
            with mock.patch.object(routing, "run_one", failing), mock.patch.object(sys, "argv", argv), \
                    mock.patch.object(routing.signal, "signal"), \
                    mock.patch.object(routing, "STOPPING", threading.Event()), self.assertRaises(OSError):
                routing.main()
        self.assertEqual([1, 2], sorted(started))

    def test_each_prompt_gets_its_own_checkout_that_cannot_push(self):
        seen = []

        def fake_run(number, row, args, clone):
            urls = tuple(subprocess.run(["git", "-C", str(clone), "remote", "get-url", *push, "origin"],
                                        check=True, capture_output=True, text=True).stdout.strip()
                         for push in ([], ["--push"]))
            seen.append((clone, urls, (clone / "a.txt").read_text()))
            with (clone / "a.txt").open("a") as file:  # in place, as a hardlinked copy would share it
                file.write("changed")
            return {"n": number, "request": row[2], "pick": None, "correct": False, "must": row[3], "seconds": 1.0,
                    "exit": 0, "units": 1.0, "fetches": 0, "otherTools": []}

        with tempfile.TemporaryDirectory() as folder:
            demo, out = make_demo(folder), pathlib.Path(folder, "out")
            argv = ["routing-test", "--home", folder, "--out", str(out), "--demo", str(demo), "--only", "1,2", "--jobs", "1"]
            with mock.patch.object(routing, "run_one", fake_run), mock.patch.object(sys, "argv", argv), \
                    mock.patch.object(routing.signal, "signal"), contextlib.redirect_stdout(io.StringIO()):
                routing.main()

        self.assertEqual(2, len({clone for clone, _, _ in seen}))
        self.assertEqual({("https://example.invalid/demo.git", "disabled://routing-test")},
                         {urls for _, urls, _ in seen})
        self.assertEqual(["start", "start"], [content for _, _, content in seen])

class PlatformCheck(unittest.TestCase):
    def test_windows_is_refused_before_anything_starts(self):
        with mock.patch.object(routing.os, "name", "nt"), mock.patch.object(routing.subprocess, "run") as run, \
                mock.patch.object(routing.subprocess, "Popen") as popen, self.assertRaises(SystemExit) as raised:
            routing.main()
        self.assertIn("does not run on Windows", str(raised.exception))
        run.assert_not_called()
        popen.assert_not_called()


class SummaryCheck(unittest.TestCase):
    GOOD = {"n": 1, "correct": True, "must": False, "seconds": 1.0, "exit": 0, "units": 2.0, "fetches": 0,
            "otherTools": []}

    def test_a_complete_clean_run_passes_with_its_totals(self):
        summary = routing.summarize("m", [self.GOOD, dict(self.GOOD, n=2)])
        self.assertEqual((True, 4.0, 2.0), (summary["passed"], summary["totalUnits"], summary["medianUnits"]))

    def test_each_pass_condition_alone_fails_the_test(self):
        clean = [dict(self.GOOD, n=n) for n in range(1, 11)]
        self.assertTrue(routing.summarize("m", [*clean[:9], dict(clean[9], correct=False)])["passed"])
        for change, rows, field, value in (
                ({"correct": False}, 2, "correct", 8),
                ({"correct": False, "must": True}, 1, "missedMustPass", [1]),
                ({"seconds": 20.0}, 10, "medianSeconds", 20.0),
                ({"fetches": 2}, 1, "maxFetches", 2),
                ({"otherTools": [["bash", "cat a"]]}, 1, "promptsWithOtherTools", [1])):
            results = [dict(row, **change) if row["n"] <= rows else row for row in clean]
            summary = routing.summarize("m", results)
            self.assertEqual((False, value), (summary["passed"], summary[field]), change)

    def test_a_failed_process_cannot_pass(self):
        summary = routing.summarize("m", [self.GOOD, dict(self.GOOD, n=2, exit=124)])
        self.assertEqual((False, [2]), (summary["passed"], summary["failedRuns"]))
        self.assertEqual((None, None), (summary["totalUnits"], summary["medianUnits"]))

    def test_a_run_without_units_cannot_pass_or_total(self):
        summary = routing.summarize("m", [self.GOOD, dict(self.GOOD, n=2, units=None)])
        self.assertEqual((False, None, None), (summary["passed"], summary["totalUnits"], summary["medianUnits"]))

@POSIX_ONLY
class OptionCheck(unittest.TestCase):
    def test_bad_option_values_are_usage_errors_before_anything_is_created(self):
        with tempfile.TemporaryDirectory() as folder:
            out = pathlib.Path(folder, "out")
            for option in (["--only", "abc"], ["--only", "99"], ["--timeout", "0"], ["--timeout", "-5"],
                           ["--jobs", "0"], ["--path", str(pathlib.Path(folder, "missing"))]):
                argv = ["routing-test", "--home", folder, "--out", str(out), "--demo", folder, *option]
                with mock.patch.object(sys, "argv", argv), contextlib.redirect_stderr(io.StringIO()), \
                        self.assertRaises(SystemExit) as raised:
                    routing.main()
                self.assertEqual((2, False), (raised.exception.code, out.exists()), option)


def is_running(pid):
    """A zombie has stopped, though it still takes signals until something reaps it."""
    state = subprocess.run(["ps", "-o", "stat=", "-p", str(pid)], capture_output=True, text=True).stdout.strip()
    return bool(state) and not state.startswith("Z")


class TimeoutCheck(unittest.TestCase):
    @unittest.skipUnless(os.name == "posix", "only POSIX keeps zombies")
    def test_an_unreaped_process_is_not_running(self):
        with subprocess.Popen(["true"]) as child:
            for _ in range(50):
                if not is_running(child.pid):
                    break
                time.sleep(0.1)
            self.assertFalse(is_running(child.pid))
        self.assertTrue(is_running(os.getpid()))

    @unittest.skipUnless(os.name == "posix", "the stand-in for copilot is a shell script")
    def test_a_run_still_starting_at_an_interrupt_is_stopped(self):
        stopping = threading.Event()
        stopping.set()
        with tempfile.TemporaryDirectory() as folder:
            root = pathlib.Path(folder)
            (root / "copilot").write_text("#!/bin/sh\nexec sleep 60\n")
            (root / "copilot").chmod(0o755)
            args = argparse.Namespace(home=root, out=root, path=root, model="m", timeout=20, origin="")
            with mock.patch.object(routing, "STOPPING", stopping):
                result = routing.run_one(1, (["direct"], "attended", "Fix it.", False), args, root)
        self.assertEqual(-signal.SIGKILL, result["exit"])

    def time_out(self, ending, start="sleep 60"):
        """Run a stand-in copilot that leaves a child behind; return the exit code and whether the child lives."""
        with tempfile.TemporaryDirectory() as folder:
            root = pathlib.Path(folder)
            (root / "copilot").write_text(f"#!/bin/sh\n{start} &\necho $! > child.pid\n{ending}\n")
            (root / "copilot").chmod(0o755)
            args = argparse.Namespace(home=root, out=root, path=root, model="m", timeout=2, origin="")
            result = routing.run_one(1, (["direct"], "attended", "Fix it.", False), args, root)
            child = int((root / "child.pid").read_text())
        for _ in range(50):
            if not is_running(child):
                break
            time.sleep(0.1)
        running = is_running(child)
        if running:
            os.kill(child, signal.SIGKILL)
        return result["exit"], running

    @unittest.skipUnless(os.name == "posix", "the stand-in for copilot is a shell script")
    def test_a_timed_out_run_takes_its_children_with_it(self):
        self.assertEqual((124, False), self.time_out("wait"))

    @unittest.skipUnless(os.name == "posix", "the stand-in for copilot is a shell script")
    def test_a_child_outliving_the_launcher_is_stopped_too(self):
        self.assertEqual((124, False), self.time_out("exit 0"))

    @unittest.skipUnless(os.name == "posix", "the stand-in for copilot is a shell script")
    def test_a_child_that_left_the_process_group_is_stopped_too(self):
        leaves = f'"{sys.executable}" -c "import os, time; os.setsid(); time.sleep(60)"'
        self.assertEqual((124, False), self.time_out("wait", leaves))

    @unittest.skipUnless(os.name == "posix", "the stand-in for copilot is a shell script")
    def test_a_child_left_by_a_run_that_ended_is_stopped(self):
        self.assertEqual((0, False), self.time_out("exit 0", "sleep 60 >/dev/null 2>&1"))

    @POSIX_ONLY
    def test_a_failed_process_listing_still_kills_the_run(self):
        for failure in (FileNotFoundError("ps"), subprocess.CalledProcessError(1, "ps")):
            process = mock.Mock(pid=999_999_999)
            with mock.patch.object(routing.subprocess, "run", side_effect=failure), \
                    mock.patch.object(routing.os, "killpg"), \
                    contextlib.redirect_stderr(io.StringIO()):
                routing.kill_tree(process)
            process.kill.assert_called_once_with()


if __name__ == "__main__":
    unittest.main()
