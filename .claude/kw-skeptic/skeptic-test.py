#!/usr/bin/env python3
"""Tests for skeptic.py. They start no model. Run: python3 skeptic-test.py"""
import pathlib, re, subprocess, sys, tempfile, unittest

sys.dont_write_bytecode = True
HERE = pathlib.Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import skeptic  # noqa: E402

AGENTS = HERE.parent / "agents"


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
        self.put("tests/ATests.cs", "check\n")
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
            self.answer(name, answers.get(name, "No findings.\n"))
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
        self.found(tests1="- **Critical** \u2014 `src/B.cs:7`: b\n", code1="- **Minor** \u2014 `src/A.cs:2`: a\n")
        given = (self.work / "settle.md").read_text().split("# The reports")[1]
        self.assertEqual(given.split(skeptic.LAST_LINE)[0].strip(), "F001 | `src/A.cs:2`: a\nF002 | `src/B.cs:7`: b")

    def test_a_worker_without_a_readable_answer_is_asked_again_and_then_named(self):
        self.prepare()
        for name in ("plan1", "code1", "docs1"):
            self.answer(name, "No findings.\n")
        self.assertEqual(re.findall(r"(?m)^again: (\w+) \|", self.call("number", self.work)), ["tests1"])
        self.answer("tests1", "All good here!\n")
        self.assertIn("again: tests1", self.call("number", self.work))
        self.call("number", self.work, "--go-on")
        self.assertTrue(self.call("report", self.work).startswith("STATUS: INCOMPLETE \u2014 tests1\n"))

    def test_a_finding_in_another_form_is_not_lost(self):
        said = self.found(code1="- **Major** \u2014 `src/A.cs:2`: a\n- Critical: src/A.cs loses data\n")
        self.assertIn("again: code1", said)
        self.call("number", self.work, "--go-on")
        self.answer("settle", "F001 | Major | src/A.cs:2 | a | b\n")
        self.assertIn("code1 wrote a line that is not in the agreed form: - Critical: src/A.cs loses data", self.call("report", self.work))

    def test_joined_reports_keep_every_place(self):
        self.found(code1="- **Major** \u2014 `src/A.cs:2`: a\n- **Minor** \u2014 `src/B.cs:7`: b\n")
        self.answer("settle", "F001 F2 | Critical | src/A.cs:2 | loses data | save first\n")
        said = self.call("report", self.work)
        self.assertTrue(said.startswith("STATUS: COMPLETE\n\nFINDINGS: 1 critical, 0 major, 0 minor\n"), said)
        self.assertIn("- **Critical** \u2014 `src/A.cs:2`: loses data Fix: save first (F001, F002; reported at `src/B.cs:7`)", said)

    def test_a_drop_needs_a_line_that_is_really_there(self):
        self.found(code1="- **Major** \u2014 `src/A.cs:2`: a\n- **Minor** \u2014 `src/B.cs:7`: b\n")
        for answer, gone in (("wrong | src/A.cs:2 | `if (ready) Run();`", True), (f"wrong | {self.repo}/src/A.cs:2 | `if (ready) Run();`", True), ("wrong | src/A.cs:2 | `if (ready) Stop();`", False),
                             ("handled | src/A.cs:2 | `;`", False), ("nobody | - | searched for callers of Run", True), ("nobody | - | ", False), ("unlikely | src/A.cs:2 | `if (ready) Run();`", False),
                             (f"chosen | {self.work}/request.md:1 | `Blank names are refused on purpose.`", True), (f"wrong | {self.work}/code1.answer.md:1 | `src/A.cs:2`", False)):
            self.answer("settle", f"F001 | dropped | {answer}\nF002 | Minor | src/B.cs:7 | b | c\n")
            found, dropped = self.call("report", self.work).split("DROPPED: ")
            self.assertEqual("`src/A.cs:2`: a" in dropped, gone, answer)
            self.assertEqual("- **Major** \u2014 `src/A.cs:2`: a (F001, as reported)" in found, not gone, answer)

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
