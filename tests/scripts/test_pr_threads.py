"""Tests for the review-loop skill's pr_threads.py, over an in-memory gh. No network, no real clock.

Run: python3 -m unittest discover -s tests/scripts
"""
import importlib.util
import json
import pathlib
import sys
import tempfile
import unittest

# A cache folder beside the script would ship as a skill file and fail the packaging tests.
sys.dont_write_bytecode = True
ROOT = pathlib.Path(__file__).resolve().parents[2]
SCRIPT = ROOT / "products/kyber-squad/skills/kw-review-loop/scripts/pr_threads.py"
spec = importlib.util.spec_from_file_location("pr_threads", SCRIPT)
pt = importlib.util.module_from_spec(spec)
spec.loader.exec_module(pt)

HEAD = "a" * 40


def comment(cid, body="finding", author="kilo-code-bot", kind="Bot", mine=False):
    return {"databaseId": cid, "body": body, "viewerDidAuthor": mine,
            "author": {"login": author, "__typename": kind}}


def thread(cid, *more, resolved=False, **first):
    return {"id": f"T{cid}", "isResolved": resolved, "isOutdated": False, "path": "a.cs", "line": 3,
            "comments": {"nodes": [comment(cid, **first), *more]}}


class FakeGh:
    def __init__(self, threads=(), page_size=100, runs=(), summary="**Status:** 12 Issues Found"):
        self.items, self.page_size, self.runs = list(threads), page_size, list(runs)
        self.summary, self.head, self.on_pr = summary, HEAD, True
        self.thread_reads, self.replies, self.resolved, self.fail_replies = 0, [], [], set()

    def __call__(self, *args):
        text = " ".join(args)
        fields = dict(a.split("=", 1) for a in args if "=" in a and not a.startswith("repos/"))
        if "resolveReviewThread" in text:
            self.resolved.append(fields["id"])
            return json.dumps({"data": {"resolveReviewThread": {"thread": {"isResolved": True}}}})
        if "reviewThreads" in text:
            self.thread_reads += 1
            start = int(fields.get("cursor", 0))
            end = start + self.page_size
            return self.pull({"reviewThreads": {
                "pageInfo": {"hasNextPage": end < len(self.items), "endCursor": str(end)},
                "nodes": self.items[start:end]}})
        if args[:2] == ("api", "graphql"):
            bot = {"author": {"login": "kilo-code-bot", "__typename": "Bot"}, "body": self.summary,
                   "url": "u", "updatedAt": "t"}
            return self.pull({"state": "OPEN", "isDraft": False, "headRefName": "b", "headRefOid": self.head,
                              "isCrossRepository": False, "maintainerCanModify": True,
                              "comments": {"nodes": [bot]}, "reviews": {"nodes": []}})
        if args[1].endswith("/replies"):
            cid = int(args[1].split("/")[-2])
            if cid in self.fail_replies:
                raise pt.GhError("HTTP 502")
            self.replies.append((cid, fields["body"]))
            return "{}"
        if "/compare/" in args[1]:
            return json.dumps({"status": "ahead" if self.on_pr else "diverged"})
        if "/check-runs" in args[1]:
            run = self.runs.pop(0) if len(self.runs) > 1 else (self.runs or [None])[0]
            if isinstance(run, Exception):
                raise run
            return json.dumps({"total_count": 1 if run else 0, "check_runs": [run] if run else []})
        return json.dumps({"head": {"sha": self.head}})

    @staticmethod
    def pull(body):
        return json.dumps({"data": {"repository": {"pullRequest": body}}})


def check(status="completed", conclusion="success", run=1, slug="kilo-code-bot"):
    return {"id": run, "name": "Kilo Code Review", "app": {"slug": slug}, "status": status,
            "conclusion": conclusion}


def request(gh):
    return pt.PullRequest(gh, "o/r", 7)


def outcome(cid, kind="fixed", text="guard added", commit="abc1234"):
    return {"comment_id": cid, "outcome": kind, "text": text, "commit": commit if kind == "fixed" else ""}


class ListTests(unittest.TestCase):
    def test_reads_every_page_and_drops_resolved_threads(self):
        gh = FakeGh([thread(n, resolved=n == 2) for n in range(1, 6)], page_size=2)
        found = pt.inventory(request(gh))
        self.assertEqual([1, 3, 4, 5], [t["comment_id"] for t in found["open_threads"]])
        self.assertEqual("**Status:** 12 Issues Found", found["summaries"][0]["body"])

    def test_names_who_each_thread_belongs_to(self):
        gh = FakeGh([thread(1), thread(2, author="ann", kind="User"),
                     thread(3, comment(9, "I disagree", "ann", "User")),
                     thread(4, author="github-advanced-security")])
        kinds = [t["kind"] for t in pt.inventory(request(gh))["open_threads"]]
        self.assertEqual(["bot", "human", "human", "security"], kinds)

    def test_reports_findings_already_answered_with_evidence(self):
        ours = comment(9, f"Not changed: the caller checks it\n\n{pt.FOOTER}", "dev", "User", mine=True)
        found = pt.inventory(request(FakeGh([thread(1, ours, resolved=True)])))
        self.assertEqual("Not changed: the caller checks it", found["answered_before"][0]["answer"])

    def test_unreadable_pull_request_is_an_error_not_an_empty_list(self):
        def gh(*_):
            return json.dumps({"data": {"repository": {"pullRequest": None}}})
        self.assertEqual(2, pt.main(["list", "7", "--repo", "o/r"], gh=gh))


class ReplyTests(unittest.TestCase):
    def send(self, gh, items, apply=True):
        self.lines = []
        return pt.reply(request(gh), items, apply, out=self.lines.append)

    def test_dry_run_posts_nothing(self):
        gh = FakeGh([thread(1)])
        self.assertEqual(0, self.send(gh, [outcome(1)], apply=False))
        self.assertEqual(([], []), (gh.replies, gh.resolved))

    def test_resolves_fixed_and_answered_but_not_open(self):
        gh = FakeGh([thread(1), thread(2), thread(3)])
        self.send(gh, [outcome(1), outcome(2, "answered"), outcome(3, "open")])
        self.assertEqual(["T1", "T2"], gh.resolved)
        self.assertIn("Fixed in [`abc1234`](https://github.com/o/r/commit/abc1234)", gh.replies[0][1])
        self.assertTrue(all(pt.FOOTER in body for _, body in gh.replies))

    def test_never_resolves_a_persons_thread_or_dismisses_a_security_finding(self):
        gh = FakeGh([thread(1, author="ann", kind="User"), thread(2, author="github-advanced-security"),
                     thread(3, author="github-advanced-security")])
        self.send(gh, [outcome(1), outcome(2, "answered"), outcome(3)])
        self.assertEqual(["T3"], gh.resolved)
        self.assertEqual(3, len(gh.replies))

    def test_our_own_account_without_the_footer_counts_as_a_person(self):
        gh = FakeGh([thread(1, author="dev", kind="User", mine=True)])
        self.send(gh, [outcome(1)])
        self.assertEqual([], gh.resolved)

    def test_second_run_resolves_without_replying_again(self):
        body = pt.reply_body("o/r", outcome(1))
        gh = FakeGh([thread(1, comment(9, body, "dev", "User", mine=True))])
        self.assertEqual(0, self.send(gh, [outcome(1)]))
        self.assertEqual(([], ["T1"]), (gh.replies, gh.resolved))

    def test_reads_the_threads_once_for_many_replies(self):
        gh = FakeGh([thread(n) for n in range(1, 21)])
        self.send(gh, [outcome(n) for n in range(1, 21)])
        self.assertEqual(1, gh.thread_reads)

    def test_refuses_a_commit_that_is_not_on_the_pull_request(self):
        gh = FakeGh([thread(1)])
        gh.on_pr = False
        with self.assertRaises(pt.InputError):
            self.send(gh, [outcome(1)])
        self.assertEqual([], gh.replies)

    def test_one_failure_is_reported_and_the_rest_still_post(self):
        gh = FakeGh([thread(1), thread(2)])
        gh.fail_replies = {1}
        self.assertEqual(1, self.send(gh, [outcome(1), outcome(2), outcome(99)]))
        self.assertEqual(["T2"], gh.resolved)
        self.assertEqual(2, sum(line.startswith("FAIL") for line in self.lines))

    def test_bad_outcomes_are_refused_before_anything_is_read(self):
        bad = [{}, [1], [outcome(1, "declined")], [outcome(1, text=" ")], [outcome(1, commit="")],
               [outcome(1, commit="$(id)")], [outcome(True)], [outcome(1), outcome(1)]]
        for value in bad:
            with self.subTest(value=value), tempfile.TemporaryDirectory() as folder:
                path = pathlib.Path(folder, "o.json")
                path.write_text(json.dumps(value), encoding="utf-8")
                gh = FakeGh([thread(1)])
                self.assertEqual(2, pt.main(["reply", "7", str(path), "--repo", "o/r", "--apply"], gh=gh))
                self.assertEqual(0, gh.thread_reads)


class WaitTests(unittest.TestCase):
    def wait(self, gh, reviewer="kilo-code-bot", ignored=(), sha=HEAD):
        self.now = 0

        def sleep(seconds):
            self.now += seconds
        return pt.wait(request(gh), reviewer, sha, 120, 30, ignored, clock=lambda: self.now, sleep=sleep)

    def test_green_check_still_hands_back_the_open_findings(self):
        gh = FakeGh([thread(1)], runs=[None, check("in_progress", None), check()])
        code, answer = self.wait(gh, "kilo-code-bot[bot]")
        self.assertEqual((0, "finished"), (code, answer["result"]))
        self.assertEqual(1, len(answer["findings"]["open_threads"]))
        self.assertIn("12 Issues Found", answer["findings"]["summaries"][0]["body"])

    def test_crashed_check_is_never_finished(self):
        for conclusion in ("failure", "cancelled", "timed_out", "skipped"):
            with self.subTest(conclusion=conclusion):
                code, answer = self.wait(FakeGh(runs=[check(conclusion=conclusion)]))
                self.assertEqual((3, "crashed"), (code, answer["result"]))

    def test_ignored_crash_and_other_apps_do_not_count(self):
        self.assertEqual(4, self.wait(FakeGh(runs=[check(conclusion="failure", run=5)]), ignored=[5])[0])
        code, answer = self.wait(FakeGh(runs=[check(slug="github-actions")]))
        self.assertEqual((4, "the reviewer never started"), (code, answer["note"]))

    def test_new_head_ends_the_wait(self):
        self.assertEqual(5, self.wait(FakeGh(runs=[check()]), sha="b" * 40)[0])

    def test_passing_outage_does_not_end_the_wait(self):
        self.assertEqual(0, self.wait(FakeGh(runs=[pt.GhError("HTTP 502"), check()]))[0])


if __name__ == "__main__":
    unittest.main()
