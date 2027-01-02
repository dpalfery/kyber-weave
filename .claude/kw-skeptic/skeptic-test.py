#!/usr/bin/env python3
"""Tests for skeptic.py. They start no model. Run: python3 skeptic-test.py"""
import json, os, pathlib, re, subprocess, sys, tempfile, unittest
from unittest import mock

sys.dont_write_bytecode = True
HERE = pathlib.Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import skeptic  # noqa: E402

AGENTS = HERE.parent / "agents"
NOTHING_FOUND = "## src/A.cs\nNo findings.\n\n## tests/ATests.cs\nNo findings.\n"


class Review(unittest.TestCase):
    """A small repository with one change, reviewed from the command line as the agent does it."""

    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.repo = pathlib.Path(folder.name).resolve() / "repo"
        self.put(".gitignore", ".agent_scratchpad/\n")
        self.put("REVIEW.md", "## Ground rules\n\nName a failure.\n")
        self.put("src/A.cs", "one\ntwo\n")
        self.git("init", "-q", "-b", "main")
        self.commit("start")
        self.git("checkout", "-q", "-b", "work")
        self.put("src/A.cs", "one\nif (ready) Run();\n")
        self.put("tests/ATests.cs", "check that it runs\n")
        self.commit("change")

    def put(self, name, text):
        path = self.repo / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text)

    def git(self, *args):
        subprocess.run(["git", "-C", str(self.repo), "-c", "user.name=t", "-c", "user.email=t@example.com", "-c", "commit.gpgsign=false", "-c", "core.hooksPath=/dev/null", *args], check=True, capture_output=True)

    def commit(self, message):
        self.git("add", "-A")
        self.git("commit", "-q", "-m", message)

    def on_main(self, name, text):
        """Put a file in the code before the change."""
        self.git("checkout", "-q", "main")
        self.put(name, text)
        self.commit("before")
        self.git("checkout", "-q", "work")
        self.git("merge", "-q", "main", "-m", "main")

    def call(self, *args, text="Run only when ready. Blank names are refused on purpose.", code=0):
        done = subprocess.run([sys.executable, "-B", str(HERE / "skeptic.py"), *map(str, args)], input=text, capture_output=True, text=True)
        self.assertEqual(done.returncode, code, done.stdout + done.stderr)
        return done.stdout

    def prepare(self, *more):
        said = self.call("prepare", "--repo", self.repo, "--base", "main", "--request", "-", *more)
        self.work = pathlib.Path(re.match(r"work: (.+)", said)[1])
        return said

    def answer(self, name, text):
        (self.work / f"{name}.answer.md").write_text(text)

    def found(self, **answers):
        """Prepare, answer for every worker, and number."""
        said = self.prepare()
        for name in re.findall(r"(?m)^start: (\w+) \|", said):
            self.answer(name, answers.get(name, NOTHING_FOUND))
        return self.call("number", self.work)

    def test_each_worker_gets_the_reviewer_its_own_checks_and_an_end_mark(self):
        said = self.prepare()
        self.assertEqual(re.findall(r"(?m)^start: (\w+) \|", said), ["plan1", "code1", "tests1", "docs1"])
        for name, part in (("plan1", "plan"), ("code1", "code"), ("tests1", "tests"), ("docs1", "documents")):
            text = (self.work / f"{name}.md").read_text()
            self.assertTrue(text.startswith(skeptic.text_of("reviewer")))
            self.assertEqual(re.findall(r"(?m)^Your part is the (\w+)\.", text), [part])
            self.assertTrue(text.endswith(f"\n{skeptic.LAST_LINE}\n"))
            self.assertIn("Name a failure.", text)
            self.assertIn(f"Your assignment: {self.work}/{name}.md. Your answer: {self.work}/{name}.answer.md.", said)

    def test_the_work_folder_is_not_part_of_the_repository(self):
        self.prepare()
        self.assertTrue(self.work.is_relative_to(self.repo / ".agent_scratchpad"))
        self.put(".gitignore", "")
        self.commit("no scratch folder")
        self.prepare()
        self.assertFalse(self.work.is_relative_to(self.repo))

    def test_what_is_not_committed_is_reviewed_and_what_git_does_not_track_is_named(self):
        self.put("src/A.cs", "one\nuncommitted\n")
        self.put("src/New.cs", "new\n")
        self.found()
        self.assertIn("+uncommitted", (self.work / "diff.patch").read_text())
        self.assertIn("`src/New.cs`, so it was not reviewed", self.call("report", self.work))

    def test_it_stops_when_something_is_missing(self):
        for args, text, why in ((("--base", "main", "--request", "-"), " ", "the request is empty"), (("--base", "main", "--request", "nowhere.md"), "", "is not a file"),
                                (("--base", "work", "--request", "-"), "x", "nothing changed"), (("--base", "main", "--request", "-", "--plan", "no.md"), "x", "there is no plan")):
            said = self.call("prepare", "--repo", self.repo, *args, text=text, code=2)
            self.assertTrue(said.startswith("STATUS: BLOCKED"), said)
            self.assertIn(why, said)

    def test_the_settler_sees_neither_severity_nor_who_found_it(self):
        self.found(tests1="## tests/ATests.cs\n- **Critical** \u2014 `src/B.cs:7`: b\n", code1="- **Minor** \u2014 `src/A.cs:2`: a\n")
        given = (self.work / "settle.md").read_text().split("# The reports")[1]
        self.assertEqual(given.split(skeptic.LAST_LINE)[0].strip(), "F001 | `src/A.cs:2`: a\nF002 | `src/B.cs:7`: b")

    def left_out(self, said):
        """The files that each worker is asked to add, by the name of the worker."""
        return dict(re.findall(r"(?m)^again: (\w+) \|.*Do only these, and add them to it: (.+)$", said))

    def test_a_worker_without_a_readable_answer_is_asked_again_and_then_named(self):
        self.prepare()
        for name in ("plan1", "code1", "docs1"):
            self.answer(name, NOTHING_FOUND)
        self.assertEqual(re.findall(r"(?m)^again: (\w+) \|", self.call("number", self.work)), ["tests1"])
        self.answer("tests1", "All good here!\n")
        self.assertIn("again: tests1", self.call("number", self.work))
        self.call("number", self.work, "--go-on")
        self.assertTrue(self.call("report", self.work).startswith("STATUS: INCOMPLETE \u2014 tests1\n"))

    def test_a_file_the_answer_does_not_name_is_done_before_the_findings_are_numbered(self):
        self.put("src/B.cs", "three\n")
        self.put("docs/b.md", "It always runs.\n")
        self.commit("more")
        said = self.found(code1="## src/A.cs\n- **Major** \u2014 `src/A.cs:2`: a\n", docs1="No findings.\n")
        self.assertEqual(self.left_out(said), {"code1": "`src/B.cs`", "docs1": "`docs/b.md`"})
        self.answer("code1", "### `src/A.cs`\n- **Major** \u2014 `src/A.cs:2`: a\n\n   ### `src/B.cs`\nNo findings.\n")
        self.answer("docs1", "- **Minor** \u2014 `docs/b.md:1`: it does not\n")
        self.assertIn("start: settle", self.call("number", self.work))

    def test_a_file_that_is_still_not_named_makes_the_review_incomplete(self):
        self.found(code1="No findings.\n")
        self.call("number", self.work, "--go-on")
        self.assertTrue(self.call("report", self.work).startswith("STATUS: INCOMPLETE \u2014 code1 left out src/A.cs\n"))

    def test_a_file_is_not_named_by_a_longer_path_or_by_the_text_of_a_finding(self):
        self.put("README.md", "Read docs/README.md.\n")
        self.put("docs/README.md", "one\n")
        self.commit("more")
        for answer in ("## docs/README.md\nNo findings.\n", "## docs/README.md\n- **Minor** \u2014 `docs/README.md:1`: not what README.md says\n"):
            self.assertEqual(self.left_out(self.found(docs1=answer)), {"docs1": "`README.md`"}, answer)
        self.answer("docs1", f"## {self.repo.resolve()}/docs/README.md\nNo findings.\n\n## ./README.md\nNo findings.\n")
        self.assertIn("No findings to settle", self.call("number", self.work))

    def test_a_file_is_not_named_by_a_longer_name_around_it(self):
        for name in ("docs/a.md", "docs/a.md notes.md", "notes.md", "B.cs", "lib+B.cs"):
            self.put(name, "one\n")
        self.commit("more")
        said = self.found(code1="## src/A.cs\nNo findings.\n\n## lib+B.cs\nNo findings.\n", docs1="## docs/a.md notes.md\nNo findings.\n")
        self.assertEqual(self.left_out(said), {"code1": "`B.cs`", "docs1": "`docs/a.md`, `notes.md`"})
        self.answer("code1", "## src/A.cs, B.cs and lib+B.cs\nNo findings.\n")
        self.answer("docs1", "## docs/a.md notes.md\nNo findings.\n\n## docs/a.md\n- **Minor** \u2014 `notes.md:1`: a\n")
        self.assertIn("start: settle", self.call("number", self.work))

    def test_a_rule_that_shows_a_diff_is_not_a_file(self):
        self.on_main("REVIEW.md", "## Ground rules\n\n```diff\n-old\n+new\n```\n")
        said = self.found()
        self.assertIn("## Ground rules\n\n```diff", (self.work / "code1.md").read_text())
        self.assertIn("No findings to settle", said)

    def test_an_unusual_file_name_is_on_the_list(self):
        shown = {"src/B.cs (deleted)": "src/B.cs (deleted)", "src/a\tb.cs": r"src/a\tb.cs", r"src/a\tb.cs": r"src/a\\tb.cs", "src/c`d.cs": r"src/c\x60d.cs",
                 "src/two\nlines.cs": r"src/two\nlines.cs", "src/u\x85v.cs": r"src/u\x85v.cs", "src/u\u2028v.cs": r"src/u\u2028v.cs", "src/u\u2029v.cs": r"src/u\u2029v.cs"}
        for name in shown:
            self.put(name, "one\n")
        self.commit("more")
        self.assertEqual(self.left_out(self.found()), {"code1": ", ".join(f"`{name}`" for name in shown.values())})
        for name in shown.values():  # each one alone, so that no name stands for another
            self.answer("code1", "## src/A.cs\nNo findings.\n" + "".join(f"- **Minor** \u2014 `{other}:1`: a\n" for other in shown.values() if other != name))
            self.assertEqual(self.left_out(self.call("number", self.work)), {"code1": f"`{name}`"})

    def test_each_worker_names_a_file_that_was_cut_into_parts(self):
        rows = [f"{n}\n" for n in range(300)]
        self.on_main("src/Big.cs", "".join(rows))
        rows[0] = rows[-1] = "x" * (skeptic.ITEM_TOKENS * 3) + "\n"
        self.put("src/Big.cs", "".join(rows))
        self.commit("more")
        self.assertEqual(self.left_out(self.found()), {"code1": "`src/Big.cs`", "code2": "`src/Big.cs`"})
        self.answer("code1", "## src/A.cs\nNo findings.\n\n## src/Big.cs, part 1 of 2\nNo findings.\n")
        self.answer("code2", "## src/Big.cs\nNo findings.\n")
        self.assertIn("No findings to settle", self.call("number", self.work))

    def test_a_file_left_out_is_reported_when_the_answer_also_has_a_line_in_another_form(self):
        self.put("src/B.cs", "three\n")
        self.commit("more")
        self.found(code1="## src/A.cs\n- **Major** \u2014 `src/A.cs:2`: a\n- Critical: it loses data\n")
        self.call("number", self.work, "--go-on")
        self.answer("settle", "F001 | major | `src/A.cs:2` | a | b\n")
        self.assertTrue(self.call("report", self.work).startswith("STATUS: INCOMPLETE \u2014 code1 left out src/B.cs\n"))

    def test_a_deleted_file_is_named_without_its_mark(self):
        self.git("rm", "-q", "src/A.cs")
        self.commit("gone")
        self.assertIn("No findings to settle", self.found())

    def test_a_finding_in_another_form_is_not_lost(self):
        said = self.found(code1="- **Major** \u2014 `src/A.cs:2`: a\n- Critical: src/A.cs loses data\n")
        self.assertIn("again: code1", said)
        self.call("number", self.work, "--go-on")
        self.answer("settle", "F001 | Major | src/A.cs:2 | a | b\n")
        self.assertIn("code1 wrote a line that is not in the agreed form: - Critical: src/A.cs loses data", self.call("report", self.work))

    def test_a_finding_without_a_bullet_is_not_lost(self):
        for line in ("**Critical** \u2014 src/A.cs:9: loses data", "> - **Critical** \u2014 `src/A.cs:9`: loses data", "Critical: loses data"):
            self.assertIn("again: code1", self.found(code1=f"- **Major** \u2014 `src/A.cs:2`: a\n{line}\n"), line)
        for _ in range(2):
            self.call("number", self.work, "--go-on")
        self.assertEqual(self.call("report", self.work, "--go-on").count("Critical: loses data"), 1)

    def test_a_sentence_that_starts_with_a_severity_is_no_finding(self):
        self.assertIn("start: settle", self.found(code1="- **Major** \u2014 `src/A.cs:2`: a\nMinor detail: the helper is used elsewhere too.\n"))

    def test_an_answer_that_cannot_be_read_is_shown(self):
        self.found(code1="**Critical** \u2014 src/A.cs:9: loses data\n")
        self.call("number", self.work, "--go-on")
        said = self.call("report", self.work)
        self.assertTrue(said.startswith("STATUS: INCOMPLETE \u2014 code1\n"), said)
        self.assertIn("**Critical** \u2014 src/A.cs:9: loses data", said)

    def test_a_review_that_an_older_script_started_can_be_finished(self):
        for name in re.findall(r"(?m)^start: (\w+) \|", self.prepare()):
            self.answer(name, "No findings.\n")
        for step, said in (("number", "No findings to settle"), ("report", "STATUS: COMPLETE")):
            state = json.loads((self.work / "state.json").read_text())
            (self.work / "state.json").write_text(json.dumps({key: value for key, value in state.items() if key not in ("odd", "lists")}))
            self.assertTrue(self.call(step, self.work).startswith(said), step)

    def test_a_note_an_older_script_saved_is_shown_once(self):
        self.found(code1="**Critical** \u2014 src/A.cs:9: loses data\n")
        self.call("number", self.work, "--go-on")
        state = json.loads((self.work / "state.json").read_text())
        state["notes"] += state.pop("odd")
        (self.work / "state.json").write_text(json.dumps(state))
        self.call("number", self.work, "--go-on")
        self.assertEqual(self.call("report", self.work).count("src/A.cs:9: loses data"), 1)

    def test_joined_reports_keep_every_place(self):
        self.found(code1="- **Major** \u2014 `src/A.cs:2`: a\n- **Minor** \u2014 `src/B.cs:7`: b\n")
        self.answer("settle", "F001 F2 | Critical | src/A.cs:2 | loses data | save first\n")
        said = self.call("report", self.work)
        self.assertTrue(said.startswith("STATUS: COMPLETE\n\nFINDINGS: 1 critical, 0 major, 0 minor\n"), said)
        self.assertIn("- **Critical** \u2014 `src/A.cs:2`: loses data Fix: save first (F001, F002; reported at `src/B.cs:7`)", said)

    def test_a_drop_needs_a_line_that_is_really_there(self):
        self.found(code1="- **Major** \u2014 `src/A.cs:2`: a\n- **Minor** \u2014 `src/B.cs:7`: b\n")
        for answer, gone in (("wrong | src/A.cs:2 | `if (ready) Run();`", True), (f"wrong | {self.repo}/src/A.cs:2 | `if (ready) Run();`", True), ("wrong | src/A.cs:2 | `if (ready) Stop();`", False),
                             ("handled | src/A.cs:2 | `;`", False), ("nobody | - | `RunTwice`", True), ("nobody | - | ", False), ("unlikely | src/A.cs:2 | `if (ready) Run();`", False),
                             (f"chosen | {self.work}/request.md:1 | `Blank names are refused on purpose.`", True), (f"wrong | {self.work}/code1.answer.md:1 | `src/A.cs:2`", False)):
            self.answer("settle", f"F001 | dropped | {answer}\nF002 | Minor | src/B.cs:7 | b | c\n")
            found, dropped = self.call("report", self.work).split("DROPPED: ")
            self.assertEqual("`src/A.cs:2`: a" in dropped, gone, answer)
            self.assertEqual("- **Major** \u2014 `src/A.cs:2`: a (F001, as reported)" in found, not gone, answer)

    def test_a_wrong_drop_needs_a_line_of_the_file_it_is_about(self):
        self.found(code1="- **Major** \u2014 `src/A.cs:2`: a\n- **Minor** \u2014 `tests/ATests.cs:1`: b\n")
        for answer, left in (("F001 | dropped | wrong | tests/ATests.cs:1 | `check that it runs`", ["F001", "F002"]), ("F001 F002 | dropped | wrong | src/A.cs:2 | `if (ready) Run();`", ["F002"]),
                             ("F001 | dropped | handled | tests/ATests.cs:1 | `check that it runs`", ["F002"])):
            self.answer("settle", answer + "\n")
            self.assertEqual(re.findall(r"\((F\d+), as reported\)", self.call("report", self.work, "--go-on")), left, answer)

    def test_a_setup_nobody_has_is_searched_for(self):
        self.put("docs/setup.md", "Set KW_FAST to 1.\n")
        self.commit("a setup")
        self.put("docs/later.md", "Set KW_LATE to 1.\n")  # not in Git yet
        self.put("local.env", "KW_HERE=1\n")
        with (self.repo / ".git/info/exclude").open("a") as ignored:  # on this machine only, so no setup of the repository
            ignored.write("local.env\n")
        self.found(code1="- **Major** \u2014 `src/A.cs:2`: a\n", docs1="## docs/setup.md\nNo findings.\n")
        for proof, gone in (("`KW_SLOW`", True), ("`KW_FAST`", False), ("`KW_LATE`", False), ("`KW_HERE`", True), ("`KW_SLOW` and `KW_FAST`", False), ("`Run()`", True), ("x", False), ("`x`", False), ("searched everywhere", False)):
            self.answer("settle", f"F001 | dropped | nobody | - | {proof}\n")
            self.assertEqual("DROPPED: 1" in self.call("report", self.work), gone, proof)

    def test_a_finding_the_settler_left_makes_the_review_incomplete(self):
        self.found(code1="- **Major** \u2014 `src/A.cs:2`: a\n- **Minor** \u2014 `src/B.cs:7`: b\n")
        self.answer("settle", "F001 | Major | src/A.cs:2 | a | b\n")
        self.assertTrue(self.call("report", self.work).startswith("STATUS: INCOMPLETE \u2014 settle left F002 as reported\n"))

    def test_the_fix_is_cut_off_outside_code(self):
        self.found(code1="- **Major** \u2014 `src/A.cs:2`: a\n")
        for text, shown in (("`a | b` is always true", "`a | b` is always true (F001)"), ("`a | b` is always true | use `a & b`", "`a | b` is always true Fix: use `a & b` (F001)"),
                            ("``a ` b`` is always true | use c", "``a ` b`` is always true Fix: use c (F001)")):
            self.answer("settle", f"F001 | Major | src/A.cs:2 | {text}\n")
            self.assertIn(f"`src/A.cs:2`: {shown}", self.call("report", self.work))

    def test_a_link_is_not_followed(self):
        secret = self.repo.parent / "secret.txt"
        secret.write_text("do not send this\n")
        (self.repo / "src/Link.cs").symlink_to(secret)
        (self.repo / "src/A.cs").unlink()
        (self.repo / "src/A.cs").symlink_to(secret)
        self.commit("links")
        self.prepare()
        given = "".join(path.read_text() for path in self.work.iterdir())
        self.assertNotIn("do not send this", given)
        self.assertIn("## src/Link.cs", (self.work / "code1.md").read_text())

    def test_a_change_without_lines_is_named(self):
        for name, text in (("src/Moved.cs", "a\nb\nc\n"), ("src/run.sh", "x\n")):
            self.put(name, text)
        self.commit("more")
        self.git("branch", "-f", "main")
        self.git("mv", "src/Moved.cs", "src/Here.cs")
        (self.repo / "src/run.sh").chmod(0o755)
        self.put("src/Empty.cs", "")
        self.put("packages.lock.json", "{}\n")
        (self.repo / "caf\u00e9.bin").write_bytes(b"\0\1")
        self.commit("no lines")
        self.found()
        for where in ((self.work / "plan1.md").read_text(), self.call("report", self.work)):
            for name in ("src/Here.cs", "src/run.sh", "src/Empty.cs", "packages.lock.json", "caf\u00e9.bin"):
                self.assertIn(f"`{name}`", where)

    def test_plans_are_found_under_any_name_and_only_in_docs(self):
        self.put("docs/plans/asked.md", "a plan\n")
        self.put("secret.md", "not a plan\n")
        self.commit("before")
        self.git("branch", "-f", "main")
        self.put("docs/plans/caf\u00e9.md", "a plan\n")
        self.commit("plan")
        (self.repo.parent / "secret.md").write_text("outside\n")
        said = self.call("prepare", "--repo", self.repo, "--base", "main", "--request", "-", text="See docs/plans/asked.md, docs/plans/../../secret.md and docs/plans/../../../secret.md.")
        given = (pathlib.Path(re.match(r"work: (.+)", said)[1]) / "plan1.md").read_text().split("## The plans and decision records")[1].split("The changed files")[0]
        self.assertEqual(re.findall(r"- `(.+)`", given), ["docs/plans/caf\u00e9.md", "docs/plans/asked.md"])

    def test_docs_may_be_a_link_inside_the_repository_only(self):
        outside = self.repo.parent / "outside"
        for folder in (self.repo / "documentation", outside):
            (folder / "plans").mkdir(parents=True)
            (folder / "plans/p.md").write_text("a plan\n")
            (self.repo / "docs").unlink(missing_ok=True)
            (self.repo / "docs").symlink_to(folder)
            self.assertEqual(skeptic.plans_of("", "See docs/plans/p.md.", self.repo), [] if folder == outside else ["docs/plans/p.md"])

    def test_a_file_that_goes_away_proves_nothing(self):
        with mock.patch.object(skeptic, "squeezed", side_effect=FileNotFoundError):
            self.assertFalse(skeptic.quoted(self.repo, "src/A.cs:2", "if (ready) Run();"))

    def test_without_a_settler_every_finding_stands(self):
        self.found(code1="- **Major** \u2014 `src/A.cs:2`: a\n")
        self.assertIn("again: settle", self.call("report", self.work))
        said = self.call("report", self.work, "--go-on")
        self.assertTrue(said.startswith("STATUS: INCOMPLETE \u2014 settle\n"))
        self.assertIn("(F001, as reported)", said)

    def test_no_findings_needs_no_settler(self):
        self.assertIn("Run report", self.found())
        self.assertTrue(self.call("report", self.work, "--alone").startswith("STATUS: COMPLETE\n\nFINDINGS: 0 critical"))

    def test_code_that_changed_during_the_review_is_reported(self):
        for change in (lambda: self.put("src/A.cs", "edited\n"), lambda: self.put("src/New.cs", "x\n"), lambda: self.commit("later")):
            self.found()
            change()
            self.assertIn("the code changed during the review", self.call("report", self.work).splitlines()[0])

    def test_a_new_file_that_goes_away_or_is_edited_in_secret_is_a_change(self):
        self.put("src/New.cs", "new\n")
        before, stamp = skeptic.state_of_code(self.repo), (self.repo / "src/New.cs").stat()
        self.put("src/New.cs", "old\n")
        os.utime(self.repo / "src/New.cs", ns=(stamp.st_atime_ns, stamp.st_mtime_ns))
        edited, names = skeptic.state_of_code(self.repo), skeptic.untracked(self.repo)
        self.assertNotEqual(edited, before)
        with mock.patch.object(skeptic, "untracked", return_value=[*names, "src/Gone.cs"]):
            self.assertNotEqual(skeptic.state_of_code(self.repo), edited)

    def test_the_steps_cannot_be_run_out_of_order(self):
        self.prepare()
        self.assertIn("run number first", self.call("report", self.work, code=2))
        self.assertIn("not a folder that prepare made", self.call("number", self.repo, code=2))


class Files(unittest.TestCase):
    def test_only_two_agents_are_listed_and_both_say_so_briefly(self):
        texts = {path.stem: path.read_text() for path in AGENTS.glob("kw-skeptic*.md")}
        self.assertEqual(sorted(texts), ["kw-skeptic", "kw-skeptic-worker"])
        self.assertFalse(list((HERE.parent / "skills").glob("kw-skeptic*")))
        self.assertLess(sum(len(re.search(r'(?m)^description: "(.+)"$', text)[1]) for text in texts.values()), 350)

    def test_the_worker_has_every_tool_the_checks_name(self):
        worker = (AGENTS / "kw-skeptic-worker.md").read_text()
        for name in ("reviewer", "settler", *skeptic.PARTS):
            for tool in re.findall(r"`((?:code|docs)_\w+)`", skeptic.text_of(name)):
                self.assertIn(f"mcp__kw-docs__{tool}, ", worker)
                self.assertRegex(worker, rf"kw-docs/{tool}[,\]]")

    def test_the_agents_and_the_script_agree(self):
        parent, worker = ((AGENTS / f"{name}.md").read_text() for name in ("kw-skeptic", "kw-skeptic-worker"))
        self.assertIn(f"`{skeptic.LAST_LINE}`", worker)
        self.assertEqual(set(re.findall(r"`skeptic\.py (\w+)", parent)), {"prepare", "number", "report"})
        self.assertTrue((HERE.parents[1] / re.search(r"The script is `([^`]+)`", parent)[1]).is_file())


if __name__ == "__main__":
    unittest.main()
