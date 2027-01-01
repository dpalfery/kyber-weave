#!/usr/bin/env python3
"""Tests for the judge. Run: python3 judge-test.py

No test starts an agent: review_eval.launch is replaced.
"""
import io, json, os, pathlib, sys, tempfile, unittest
from contextlib import redirect_stdout
from unittest import mock

os.environ["KW_REVIEW_EVAL"] = tempfile.mkdtemp()
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import judge


def answer(true="yes", happens="yes", by_design="no", severity="minor", belongs="yes", area="bugs"):
    rest = (happens, by_design, severity, belongs) if true == "yes" else (None,) * 4
    return dict(zip(("true", "happens", "by_design", "severity", "belongs", "area", "why"), (true, *rest, area, "a.cs:1")))


def both(a, b=None, c=None):
    b = b or a
    return {"a": a, "b": b, "c": c, "final": judge.settle(a, b, c)}


class Settling(unittest.TestCase):
    def test_two_judges_who_agree_need_no_third(self):
        self.assertEqual(judge.settle(answer(), answer()), answer())

    def test_the_third_judge_breaks_a_tie_on_one_question_only(self):
        final = judge.settle(answer(severity="minor"), answer(severity="nitpick"), answer(severity="nitpick", area="tests"))
        self.assertEqual((final["severity"], final["area"]), ("nitpick", "bugs"))

    def test_three_answers_on_true_end_as_cannot_tell(self):
        final = judge.settle(answer("yes"), answer("no"), answer("unsure"))
        self.assertEqual(judge.group(final), "cannot tell")
        self.assertIsNone(final["severity"])

    def test_an_outvoted_judge_has_no_say_in_the_later_questions(self):
        final = judge.settle(answer("no"), answer(severity="major"), answer(severity="nitpick"))
        self.assertEqual((final["true"], final["severity"]), ("yes", "nitpick"))

    def test_later_questions_are_not_disputed_when_both_say_no(self):
        self.assertEqual(judge.disputed(answer("no"), answer("no")), [])
        self.assertEqual(judge.disputed(answer("no"), answer("no", area="tests")), ["area"])


class Groups(unittest.TestCase):
    def test_a_claim_lands_in_the_first_group_that_fits(self):
        for given, expected in ((answer("no"), "wrong"), (answer("unsure"), "cannot tell"),
                                (answer(by_design="yes", happens="no"), "by design"), (answer(happens="no", belongs="no"), "cannot happen"),
                                (answer(belongs="no", severity="nitpick"), "not this change's"), (answer(severity="nitpick"), "nitpick"),
                                (answer(), "worth fixing")):
            self.assertEqual(judge.group(given), expected)

    def test_cannot_tell_makes_the_false_count_a_range(self):
        judged = {"C001": both(answer("no")), "C002": both(answer("unsure")), "C003": both(answer())}
        _, low, high = judge.tally([{"id": i} for i in judged], judged)
        self.assertEqual((low, high), (1, 2))


class Answers(unittest.TestCase):
    def test_a_true_claim_needs_every_answer(self):
        self.assertTrue(judge.usable(answer()))
        self.assertFalse(judge.usable({**answer(), "severity": None}))
        self.assertFalse(judge.usable({**answer(), "area": "style"}))

    def test_a_wrong_claim_needs_only_its_area(self):
        self.assertTrue(judge.usable(answer("no")))

    def test_rows_are_read_from_a_fence_or_a_list(self):
        self.assertEqual(judge.rows('```json\n{"id": "C001"},\n- {"id": "C002"}\n```\nDone.\n[1]'), [{"id": "C001"}, {"id": "C002"}])


class Calibration(unittest.TestCase):
    def run_marks(self, marks, answers):
        claims = [{"id": f"C{n}", "mark": mark} for n, (mark, _) in enumerate(answers)]
        return judge.calibration(marks, claims, {f"C{n}": both(given) for n, (_, given) in enumerate(answers)})

    def test_any_pick_that_fits_is_a_match(self):
        self.assertEqual(judge.picks(answer(by_design="yes", happens="no")), {"design", "never"})
        self.assertEqual(judge.picks(answer(belongs="no")), {"fix"})
        self.assertEqual(judge.picks(answer("unsure")), set())

    def test_ten_of_twelve_pass_and_nine_do_not(self):
        marks = {str(n): "nit" for n in range(12)}
        for wrong, passed in ((2, True), (3, False)):
            given = [(str(n), answer(severity="minor" if n < wrong else "nitpick")) for n in range(12)]
            self.assertEqual(self.run_marks(marks, given)[4], passed)

    def test_a_swap_of_wrong_and_worth_fixing_fails_whatever_else_matches(self):
        marks = {str(n): "fix" for n in range(12)}
        given = [(str(n), answer("no" if n == 0 else "yes")) for n in range(12)]
        _, hits, swaps, _, passed = self.run_marks(marks, given)
        self.assertEqual((hits, swaps, passed), (11, 1, False))

    def test_a_mark_with_several_claims_needs_them_all(self):
        lines, hits, *_ = self.run_marks({"5": "nit"}, [("5", answer(severity="nitpick")), ("5", answer())])
        self.assertEqual((hits, lines[0][3]), (0, "miss"))

    def test_an_undecided_mark_is_left_out_and_too_few_marks_never_pass(self):
        marks = {str(n): "nit" for n in range(9)} | {"9": "unsure"}
        given = [(str(n), answer(severity="nitpick")) for n in range(10)]
        lines, _, _, needed, passed = self.run_marks(marks, given)
        self.assertEqual((len(lines), needed, passed), (9, None, False))

    def test_the_saved_marks_and_claims_belong_together(self):
        marks = json.loads((judge.HERE / "marks.json").read_text())["marks"]
        claims = json.loads((judge.HERE / "marked-claims.json").read_text())
        self.assertEqual((len(marks), set(marks)), (12, {c["mark"] for c in claims}))
        self.assertLessEqual(set(marks.values()), set(judge.PICKS))
        for claim in claims:
            self.assertTrue((judge.HERE / "reviews" / f"{claim['review']}.md").is_file(), claim["review"])


class Steps(unittest.TestCase):
    """Whole commands, with a scripted agent in place of Copilot."""

    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.work = pathlib.Path(temp.name).resolve()
        for part in ("tree", "pack"):
            (self.work / "cases/kw-1" / part).mkdir(parents=True)
        (self.work / "cases/kw-1/pack/diff.patch").write_text("")
        self.replies, self.prompts = {}, []
        cases = {"kw-1": {"id": "kw-1", "bugs": {"crash": "a.cs crashes", "leak": "b.cs leaks"}, "serious": ["crash"]}}
        for target, name, value in ((judge.review_eval, "WORK", self.work), (judge.review_eval, "launch", self.launch),
                                    (judge.review_eval, "load_cases", lambda: cases)):
            patch = mock.patch.object(target, name, value)
            patch.start()
            self.addCleanup(patch.stop)

    def launch(self, out, step, prompt, tree, pack, agent, model=None, session=None, docs=False):
        self.prompts.append((step, prompt))
        reply = self.replies[step]
        return reply.pop(0) if isinstance(reply, list) else reply

    def quietly(self, call, *args):
        with redirect_stdout(io.StringIO()) as out:
            call(*args)
        return out.getvalue()

    def lines(self, **given):
        return "\n".join(json.dumps({"id": i, **row}) for i, row in given.items())

    def claims(self, *reviews):
        judge.save("s", "claims", [{"id": f"C00{n}", "case": "kw-1", "review": r, "claim": f"claim {n}", "gap": False} for n, r in enumerate(reviews, 1)])
        judge.save("s", "reviews", sorted(set(reviews)))

    def test_the_split_is_made_once_and_hides_the_reviewer(self):
        review = self.work / "kw-1-run7.md"
        review.write_text("- **Major** — `a.cs:1`: crashes")
        self.replies["split-kw-1-run7"] = '{"claim": "`a.cs:1`: crashes", "gap": false}'
        self.quietly(judge.split, "s", str(review))
        self.assertEqual([(c["id"], c["claim"]) for c in judge.load("s", "claims")], [("C001", "`a.cs:1`: crashes")])
        with self.assertRaises(SystemExit):
            judge.split("s", str(review))
        self.replies["judge-a-1"] = self.replies["judge-b-1"] = self.lines(C001=answer())
        self.quietly(judge.judge, "s")
        self.assertEqual((self.work / "cases/kw-1/pack/s-judge-a-1.md").read_text(), "C001 | `a.cs:1`: crashes\n")

    def test_a_split_that_cannot_be_read_stops(self):
        review = self.work / "kw-1-run7.md"
        review.write_text("text")
        self.replies["split-kw-1-run7"] = "I found one problem."
        with self.assertRaisesRegex(SystemExit, "cannot be read"):
            judge.split("s", str(review))

    def test_only_disputed_claims_go_to_the_third_judge(self):
        self.claims("kw-1-run7", "kw-1-run7")
        self.replies = {"judge-a-1": self.lines(C001=answer(), C002=answer()), "judge-b-1": self.lines(C001=answer(), C002=answer("no")),
                        "judge-c-1": self.lines(C002=answer("no"))}
        self.quietly(judge.judge, "s")
        judged = judge.load("s", "judged")
        self.assertIsNone(judged["C001"]["c"])
        self.assertEqual(judged["C002"]["final"]["true"], "no")
        self.assertEqual((self.work / "cases/kw-1/pack/s-judge-c-1.md").read_text(), "C002 | claim 2\n")

    def test_a_missing_answer_is_asked_for_once_more_and_then_stops_the_step(self):
        self.claims("kw-1-run7")
        self.replies = {"judge-a-1": ["nothing", self.lines(C001=answer())], "judge-b-1": self.lines(C001=answer())}
        self.quietly(judge.judge, "s")
        self.assertIn("C001", self.prompts[-1][1] + self.prompts[-2][1])
        self.claims("kw-1-run7")
        self.replies = {"again": ["nothing", "nothing"]}
        with self.assertRaisesRegex(SystemExit, "no usable answer for C001"):
            judge.ask("s", "kw-1", "again", "judge.md", "", ["C001"], judge.usable)

    def test_a_finished_step_is_not_paid_for_again(self):
        self.claims("kw-1-run7")
        self.replies = {"judge-a-1": self.lines(C001=answer()), "judge-b-1": self.lines(C001=answer())}
        self.quietly(judge.judge, "s")
        self.replies = {}
        self.quietly(judge.judge, "s")
        self.assertEqual(len(self.prompts), 2)

    def test_a_changed_instruction_claim_or_model_is_asked_again(self):
        self.claims("kw-1-run7")
        self.replies = {"again": self.lines(C001=answer())}
        ask = lambda sheet="C001 | a\n", prompt="judge.md": judge.ask("s", "kw-1", "again", prompt, sheet, ["C001"], judge.usable)
        ask()
        ask()
        self.assertEqual(len(self.prompts), 1)
        self.replies = {"again": self.lines(C001=answer("no"))}
        self.assertEqual(ask("C001 | b\n")["C001"]["true"], "no")
        ask(prompt="match.md")
        with mock.patch.object(judge, "MODEL", "another"):
            ask()
        self.assertEqual(len(self.prompts), 4)
        (self.work / "cases/kw-1/pack/diff.patch").write_text("another change")
        ask()
        self.assertEqual(len(self.prompts), 5)
        for broken in ("{", "[]", "{}", '{"C001": {"id": "C001", "true": "maybe"}}'):
            for path in (self.work / "judge/s/answers").iterdir():
                path.write_text(broken)
            self.assertEqual(ask()["C001"]["true"], "no", broken)
        self.assertEqual(len(self.prompts), 9)

    def test_a_case_may_have_a_dot_in_its_name(self):
        for part in ("tree", "pack"):
            (self.work / "cases/a.b" / part).mkdir(parents=True)
        (self.work / "cases/a.b/pack/diff.patch").write_text("")
        self.replies = {"again": self.lines(C001=answer())}
        self.assertIn("C001", judge.ask("s", "a.b", "again", "judge.md", "", ["C001"], judge.usable))

    def test_a_case_cannot_lead_out_of_the_work_folder(self):
        with self.assertRaisesRegex(SystemExit, "cannot name a case"):
            judge.ask("s", "../../x", "again", "judge.md", "", ["C001"], judge.usable)

    def test_the_right_failure_in_the_wrong_file_is_noted(self):
        self.claims("kw-1-run7")
        self.replies = {f"judge-{who}-1": self.lines(C001=answer()) for who in "ab"}
        self.quietly(judge.judge, "s")
        same = self.lines(C001={"items": [], "other_file": ["crash"], "same_as": None})
        self.replies = {"match-a": same, "match-b": same}
        self.quietly(judge.match, "s")
        report = self.quietly(judge.score, "s")
        self.assertIn("right failure, wrong file, not counted as caught: C001 (kw-1-run7) describes crash", report)
        self.assertIn("at most 0 of 2", report)

    def matched(self, a, b, c=None):
        self.claims("kw-1-run7")
        judge.save("s", "judged", {"C001": both(answer())})
        row = lambda items, other: self.lines(C001={"items": items, "other_file": other, "same_as": None})
        self.replies = {"match-a": [row(*a)] * 2, "match-b": [row(*b)] * 2, **({"match-c": row(*c)} if c else {})}
        self.quietly(judge.match, "s")
        return judge.load("s", "matched")["C001"]

    def test_a_third_agent_decides_on_the_wrong_file_too(self):
        self.assertEqual(self.matched(([], ["crash"]), ([], []), ([], ["crash"]))["other_file"], ["crash"])

    def test_one_problem_cannot_be_in_the_right_and_the_wrong_file(self):
        with self.assertRaisesRegex(SystemExit, "no usable answer"):
            self.matched((["crash"], ["crash"]), (["crash"], []))

    def test_repeats_with_different_answers_are_judged_again_side_by_side(self):
        self.claims("kw-1-run7", "kw-1-run8")
        self.replies = {f"judge-{who}-1": self.lines(C001=answer(), C002=answer(severity="nitpick")) for who in "ab"}
        self.quietly(judge.judge, "s")
        same = self.lines(C001={"items": ["crash"], "other_file": [], "same_as": None}, C002={"items": ["crash"], "other_file": [], "same_as": "C001"})
        self.replies = {"match-a": same, "match-b": same, **{f"judge-{who}-again-1": self.lines(C001=answer(), C002=answer()) for who in "ab"}}
        self.quietly(judge.match, "s")
        self.assertEqual(judge.load("s", "judged")["C002"]["final"]["severity"], "minor")

    def scored(self, second, items):
        self.claims("kw-1-run7", "kw-1-run7")
        self.replies = {f"judge-{who}-1": self.lines(C001=answer(), C002=second) for who in "ab"}
        self.quietly(judge.judge, "s")
        same = self.lines(C001={"items": [], "other_file": [], "same_as": None}, C002={"items": items, "other_file": [], "same_as": None})
        self.replies = {"match-a": same, "match-b": same}
        self.quietly(judge.match, "s")
        return self.quietly(judge.score, "s")

    def test_a_claim_worth_fixing_catches_its_known_bug(self):
        report = self.scored(answer(), ["crash"])
        self.assertIn("at most 1 of 2 (50%), serious ones at most 1 of 1 (100%)", report)

    def test_a_claim_not_worth_fixing_catches_nothing_and_is_shown_to_settle(self):
        report = self.scored(answer("no"), ["crash"])
        self.assertIn("serious ones at most 0 of 1", report)
        self.assertIn("settle by hand: C002 (kw-1-run7) is 'wrong' but describes crash", report)

    def test_no_known_problem_can_be_made_up(self):
        with self.assertRaisesRegex(SystemExit, "no usable answer"):
            self.replies = {}
            self.claims("kw-1-run7")
            judge.save("s", "judged", {"C001": both(answer())})
            made_up = self.lines(C001={"items": ["invented"], "other_file": [], "same_as": None})
            self.replies = {"match-a": [made_up, made_up], "match-b": [made_up, made_up]}
            judge.match("s")


class Agreement(unittest.TestCase):
    def test_the_rare_answer_is_counted_apart(self):
        judged = {str(n): both(answer()) for n in range(18)} | {"x": both(answer("no"), answer(), answer()), "y": both(answer("no"))}
        self.assertEqual(judge.agreement(judged)["true"], (19, 20, 1, 2))
        self.assertEqual(judge.agreement(judged)["happens"][1], 18)


if __name__ == "__main__":
    unittest.main()
