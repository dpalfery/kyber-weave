"""Tests for the review-loop skill's pr_threads.py, over an in-memory gh. No network, no real clock.

Run: python3 -m unittest discover -s tests/scripts
"""
import importlib.util
import io
import json
import pathlib
import re
import sys
import tempfile
import unittest
import unittest.mock

# A cache folder beside the script would ship as a skill file and fail the packaging tests.
sys.dont_write_bytecode = True
ROOT = pathlib.Path(__file__).resolve().parents[2]
SCRIPT = ROOT / "products/kyber-squad/skills/kw-review-loop/scripts/pr_threads.py"
spec = importlib.util.spec_from_file_location("pr_threads", SCRIPT)
pt = importlib.util.module_from_spec(spec)
spec.loader.exec_module(pt)

HEAD = "a" * 40


def comment(cid, body="finding", author="kilo-code-bot", kind="Bot", mine=False):
    return {"databaseId": cid, "url": f"u{cid}", "body": body, "viewerDidAuthor": mine,
            "author": {"login": author, "__typename": kind}}


def thread(cid, *more, resolved=False, cut=False, **first):
    return {"id": f"T{cid}", "isResolved": resolved, "isOutdated": False, "path": "a.cs", "line": 3,
            "comments": {"pageInfo": {"hasNextPage": cut, "endCursor": "1" if cut else None},
                         "nodes": [comment(cid, **first), *more]}}


def note(body, author="ann", kind="User", mine=False):
    return {"body": body, "url": "u", "updatedAt": "t", "viewerDidAuthor": mine,
            "author": {"login": author, "__typename": kind}}


class FakeGh:
    def __init__(self, threads=(), page_size=100, runs=(), summary="**Status:** 12 Issues Found"):
        self.items, self.page_size, self.runs = list(threads), page_size, list(runs)
        self.notes, self.reviews = [note(summary, "kilo-code-bot", "Bot")], []
        self.status, self.later, self.stuck_cursor, self.compared = "ahead", {}, False, []
        self.joined, self.emptied = [], False  # what a second read of a thread returns
        self.head, self.on_pr, self.resolves, self.compare_error = HEAD, True, True, None
        self.thread_reads, self.replies, self.resolved, self.fail_replies = 0, [], [], set()

    def __call__(self, *args):
        text = " ".join(args)
        fields = dict(a.split("=", 1) for a in args if "=" in a and not a.startswith("repos/"))
        if "resolveReviewThread" in text:
            self.resolved.append(fields["id"])
            return json.dumps({"data": {"resolveReviewThread": {"thread": {"isResolved": self.resolves}}}})
        if "on PullRequestReviewThread" in text and "cursor" not in fields:
            found = next(t for t in self.items if t["id"] == fields["id"])
            return json.dumps({"data": {"node": {"comments": {
                "pageInfo": {"hasNextPage": False, "endCursor": "1"},
                "nodes": [] if self.emptied else [*found["comments"]["nodes"], *self.joined]}}}})
        if "on PullRequestReviewThread" in text:
            pages = self.later[fields["id"]]  # the pages after the first, which ends at cursor "1"
            number = int(fields["cursor"]) - 1
            return json.dumps({"data": {"node": {"comments": {
                "pageInfo": {"hasNextPage": number + 1 < len(pages), "endCursor": str(number + 2)},
                "nodes": pages[number]}}}})
        if "reviewThreads" in text:
            self.thread_reads += 1
            return self.page("reviewThreads", self.items, text, fields)
        if " comments(first" in text:
            return self.page("comments", self.notes, text, fields)
        if " reviews(first" in text:
            return self.page("reviews", self.reviews, text, fields)
        if args[:2] == ("api", "graphql"):
            return self.pull({"state": "OPEN", "isDraft": False, "headRefName": "b", "headRefOid": self.head,
                              "isCrossRepository": False, "maintainerCanModify": True})
        if args[1].endswith("/replies"):
            cid = int(args[1].split("/")[-2])
            if cid in self.fail_replies:
                raise pt.GhError("HTTP 502")
            self.replies.append((cid, fields["body"]))
            return "{}"
        if "/compare/" in args[1]:
            base, tip = args[1].removeprefix("repos/o/r/compare/").split("...")
            assert tip == self.head, f"compared to {tip}, not the pull request head"
            self.compared.append(base)
            if self.compare_error:
                raise pt.GhError(self.compare_error)
            return json.dumps({"status": self.status if self.on_pr else "diverged"})
        if "/check-runs" in args[1]:
            if self.runs and isinstance(self.runs[0], list):  # each inner list is one page of one answer
                number = int(args[1].rsplit("page=", 1)[1])
                return json.dumps({"total_count": sum(map(len, self.runs)),
                                   "check_runs": self.runs[number - 1] if number <= len(self.runs) else []})
            run = self.runs.pop(0) if len(self.runs) > 1 else (self.runs or [None])[0]
            if isinstance(run, Exception):
                raise run
            return json.dumps({"total_count": 1 if run else 0, "check_runs": [run] if run else []})
        return json.dumps({"head": {"sha": self.head}})

    def page(self, field, items, text, fields):
        # A field the query forgot to ask for is a field GitHub would not send.
        wanted = {"hasNextPage", "endCursor", "body", "viewerDidAuthor", "author", "login", "__typename"}
        wanted |= ({"id", "isResolved", "isOutdated", "path", "line", "databaseId"}
                   if field == "reviewThreads" else {"url", "updatedAt"})
        missing = wanted - set(re.findall(r"\w+", text))
        assert not missing, f"the {field} query does not ask for {sorted(missing)}"
        start = int(fields.get("cursor", 0))
        end = start + self.page_size
        if self.stuck_cursor:
            end, items = 0, [*items, None]
        return self.pull({field: {"pageInfo": {"hasNextPage": end < len(items), "endCursor": str(end)},
                                  "nodes": items[start:end]}})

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

    def test_reports_people_bots_and_our_own_answers_outside_threads(self):
        gh = FakeGh(page_size=2)
        gh.notes += [note("please also fix X"), note("@kilocode-bot review\n\nHead: abc", "dev", mine=True),
                     note("@alice review"), note("@bob review this null check", "dev", mine=True),
                     note(f"Summary findings: 1 fixed\n\n{pt.FOOTER}", "dev", mine=True)]
        gh.reviews = [note("Changes requested: Y"), note(""), note("old", "copilot", "Bot"),
                      note("new", "copilot", "Bot")]
        found = pt.inventory(request(gh))
        self.assertEqual(["please also fix X", "@alice review", "@bob review this null check",
                          "Changes requested: Y"],
                         [c["body"] for c in found["human_comments"]])
        self.assertEqual(["**Status:** 12 Issues Found", "old", "new"], [c["body"] for c in found["summaries"]])
        self.assertEqual(1, len(found["our_comments"]))

    def test_a_person_quoting_our_reply_is_still_a_person(self):
        quoted = f"> Not changed: it is fine\n> \n> {pt.FOOTER}\n\nI disagree"
        gh = FakeGh([thread(1, comment(9, quoted, "dev", "User", mine=True))])
        self.assertEqual("human", pt.inventory(request(gh))["open_threads"][0]["kind"])
        pt.reply(request(gh), [outcome(1)], True, out=lambda _: None)
        self.assertEqual([], gh.resolved)

    def test_an_agent_that_is_a_bot_still_knows_its_own_comments(self):
        gh = FakeGh(summary="**Status:** 1 Issue Found")
        gh.notes.append(note(f"1 fixed\n\n{pt.FOOTER}", "our-app", "Bot", mine=True))
        found = pt.inventory(request(gh))
        self.assertEqual(["**Status:** 1 Issue Found"], [c["body"] for c in found["summaries"]])
        self.assertEqual(1, len(found["our_comments"]))

    def test_a_request_written_under_our_own_review_trigger_is_not_dropped(self):
        gh = FakeGh()
        gh.notes += [note("@kilocode-bot review\nPlease also check X", "dev", mine=True)]
        self.assertEqual(["@kilocode-bot review\nPlease also check X"],
                         [c["body"] for c in pt.inventory(request(gh))["human_comments"]])

    def test_marks_a_thread_where_we_spoke_last(self):
        ours = comment(9, f"Which one?\n\n{pt.FOOTER}", "dev", "User", mine=True)
        gh = FakeGh([thread(1, ours), thread(2, ours, comment(10, "the first", "ann", "User"))])
        self.assertEqual([True, False],
                         [t["left_open_by_us"] for t in pt.inventory(request(gh))["open_threads"]])

    def test_a_failed_resolve_is_not_mistaken_for_a_thread_left_open(self):
        def answered(cid, item, **first):
            return thread(cid, comment(90 + cid, pt.reply_body("o/r", item), "dev", "User", mine=True), **first)
        gh = FakeGh([answered(1, outcome(1)), answered(2, outcome(2, "answered")),
                     answered(3, outcome(3), author="ann", kind="User"),
                     answered(4, outcome(4, "answered"), author="github-advanced-security")])
        self.assertEqual([False, False, True, True],
                         [t["left_open_by_us"] for t in pt.inventory(request(gh))["open_threads"]])

    def test_long_text_is_cut_and_the_history_block_dropped(self):
        self.assertEqual("now", pt.clip(f"now\n{pt.HISTORY_MARKER} old -->"))
        self.assertLess(len(pt.clip("x" * 9000)), 6100)

    def test_a_cut_comment_comes_with_the_address_of_the_rest(self):
        gh = FakeGh([thread(1, comment(2, "y" * 9000, "ann", "User"), body="x" * 9000)])
        found = pt.inventory(request(gh))["open_threads"][0]
        self.assertEqual(("u1", "u2"), (found["url"], found["replies"][0]["url"]))

    def test_reports_findings_already_answered_with_evidence(self):
        ours = comment(9, f"Not changed: the caller checks it\n\n{pt.FOOTER}", "dev", "User", mine=True)
        found = pt.inventory(request(FakeGh([thread(1, ours, resolved=True)])))
        self.assertEqual("Not changed: the caller checks it", found["answered_before"][0]["answer"])
        for item, count in ((outcome(1, "answered"), 1), ({**outcome(1, "answered"), "commit": "abc1234"}, 1),
                            (outcome(1), 0)):  # a finding that comes back after our own fix is looked at again
            ours = comment(9, pt.reply_body("o/r", item), "dev", "User", mine=True)
            found = pt.inventory(request(FakeGh([thread(1, ours, resolved=True)])))
            self.assertEqual(count, len(found["answered_before"]))

    def test_a_page_github_did_not_fill_is_an_error_not_a_traceback(self):
        for connection in (None, {"nodes": None, "pageInfo": {"hasNextPage": False}}, {"nodes": []}):
            with self.subTest(connection=connection):
                def gh(*_, connection=connection):
                    return FakeGh.pull({"reviewThreads": connection})
                self.assertEqual(2, pt.main(["list", "7", "--repo", "o/r"], gh=gh))

    def test_a_cursor_that_does_not_move_ends_the_read(self):
        gh = FakeGh([thread(1)])
        gh.stuck_cursor = True
        with self.assertRaises(pt.GhError):
            pt.inventory(request(gh))

    def test_a_thread_with_unreadable_comments_is_an_error_not_a_traceback(self):
        whole = thread(1)["comments"]
        for comments in (None, {**whole, "nodes": None}, {"nodes": []}):
            with self.subTest(comments=comments):
                gh = FakeGh([{**thread(1), "comments": comments}])
                self.assertEqual(2, pt.main(["list", "7", "--repo", "o/r"], gh=gh))

    def test_prints_the_footer_emoji_on_a_console_that_is_not_utf8(self):
        raw = io.BytesIO()
        console = io.TextIOWrapper(raw, encoding="cp1252")
        with unittest.mock.patch.object(pt.sys, "stdout", console):
            self.assertEqual(0, pt.main(["list", "7", "--repo", "o/r"], gh=FakeGh(summary=pt.FOOTER)))
            console.flush()
        self.assertIn(pt.FOOTER, raw.getvalue().decode("utf-8"))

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

    def test_a_recommendation_is_never_read_back_as_an_answer(self):
        for text in ("Not changed: keep it", "Fixed in [`abc1234`] elsewhere, is that enough?"):
            with self.subTest(text=text):
                self.assertEqual(("open", ""), pt.gist(pt.reply_body("o/r", outcome(1, "open", text))))

    def test_never_resolves_a_persons_thread_or_dismisses_a_security_finding(self):
        gh = FakeGh([thread(1, author="ann", kind="User"), thread(2, author="github-advanced-security"),
                     thread(3, author="github-advanced-security")])
        self.send(gh, [outcome(1), outcome(2, "answered"), outcome(3)])
        self.assertEqual(["T3"], gh.resolved)
        self.assertEqual(3, len(gh.replies))

    def test_a_person_who_joins_during_the_run_keeps_the_thread_open(self):
        gh = FakeGh([thread(1)])
        gh.joined = [comment(9, "wait, not yet", "ann", "User")]
        self.assertEqual(0, self.send(gh, [outcome(1)]))
        self.assertEqual((1, []), (len(gh.replies), gh.resolved))
        self.assertIn("leave open", self.lines[0])

    def test_a_second_read_that_comes_back_empty_fails_that_thread_only(self):
        gh = FakeGh([thread(1), thread(2)])
        gh.emptied = True
        self.assertEqual(1, self.send(gh, [outcome(1), outcome(2)]))
        self.assertEqual((2, []), (len(gh.replies), gh.resolved))
        self.assertEqual(2, sum(line.startswith("FAIL") for line in self.lines))

    def test_a_person_past_the_first_hundred_comments_is_still_seen(self):
        gh = FakeGh([thread(1, cut=True)])
        gh.later = {"T1": [[comment(101, "noted")], [comment(201, "I disagree", "ann", "User")]]}
        found = pt.inventory(request(gh))["open_threads"][0]
        self.assertEqual(("human", "I disagree"), (found["kind"], found["replies"][-1]["body"]))
        self.send(gh, [outcome(1)])
        self.assertEqual([], gh.resolved)

    def test_a_reworded_reply_is_not_posted_until_someone_answers(self):
        def said(item):
            return comment(9, pt.reply_body("o/r", item), "dev", "User", mine=True)
        old, new = outcome(1, "open", "Which one?"), outcome(1, "open", "Which do you want?")
        gh = FakeGh([thread(1, said(old))])
        self.send(gh, [new])
        self.assertEqual([], gh.replies)
        self.send(gh, [outcome(1)])
        self.assertEqual(1, len(gh.replies))
        gh = FakeGh([thread(1, said(old), comment(10, "either", "ann", "User"))])
        self.send(gh, [new])
        self.assertEqual(1, len(gh.replies))

    def test_a_bots_acknowledgement_does_not_reopen_what_we_said(self):
        for first, again in ((outcome(1, "open", "Which one?"), outcome(1, "open", "Which do you want?")),
                             (outcome(1), outcome(1, text="reworded")),
                             (outcome(1, "answered"), outcome(1, "answered", "reworded"))):
            with self.subTest(outcome=first["outcome"]):
                ours = comment(9, pt.reply_body("o/r", first), "dev", "User", mine=True)
                gh = FakeGh([thread(1, ours, comment(10, "Thanks, noted"))])
                self.send(gh, [again])
                self.assertEqual([], gh.replies)
                left = pt.inventory(request(gh))["open_threads"][0]["left_open_by_us"]
                self.assertEqual(first["outcome"] == "open", left)

    def test_the_same_answer_is_given_again_to_a_person_who_asks_again(self):
        ours = comment(9, pt.reply_body("o/r", outcome(1, "answered")), "dev", "User", mine=True)
        gh = FakeGh([thread(1, ours, comment(10, "are you sure?", "ann", "User"))])
        self.send(gh, [outcome(1, "answered")])
        self.assertEqual(1, len(gh.replies))

    def test_only_a_second_commit_earns_a_second_fixed_reply(self):
        ours = comment(9, pt.reply_body("o/r", outcome(1)), "dev", "User", mine=True)
        for commit, posts in (("abc1234def", 0), ("def5678", 1)):
            with self.subTest(commit=commit):
                gh = FakeGh([thread(1, ours)])
                self.send(gh, [outcome(1, text="reworded", commit=commit)])
                self.assertEqual(posts, len(gh.replies))

    def test_an_already_fixed_finding_cites_its_commit(self):
        gh = FakeGh([thread(1)])
        self.send(gh, [{**outcome(1, "answered"), "commit": "abc1234"}])
        self.assertTrue(gh.replies[0][1].startswith("Already fixed in [`abc1234`]"))

    def test_resolved_thread_is_left_alone(self):
        gh = FakeGh([thread(1, resolved=True)])
        self.assertEqual(0, self.send(gh, [outcome(1)]))
        self.assertEqual(([], []), (gh.replies, gh.resolved))

    def test_a_thread_github_did_not_resolve_is_a_failure(self):
        gh = FakeGh([thread(1)])
        gh.resolves = False
        self.assertEqual(1, self.send(gh, [outcome(1)]))

    def test_an_outage_is_not_reported_as_a_missing_commit(self):
        gh = FakeGh([thread(1)])
        gh.compare_error = "gh: Bad Gateway (HTTP 502)"
        with self.assertRaises(pt.GhError):
            self.send(gh, [outcome(1)])
        gh.compare_error = "gh: Not Found (HTTP 404)"
        with self.assertRaises(pt.InputError):
            self.send(gh, [outcome(1)])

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
        for item in (outcome(1), {**outcome(1, "answered"), "commit": "abc1234"}):
            with self.assertRaises(pt.InputError):
                self.send(gh, [item])
        self.assertEqual([], gh.replies)

    def test_accepts_the_head_commit_itself(self):
        gh = FakeGh([thread(1)])
        gh.status = "identical"
        self.assertEqual(0, self.send(gh, [outcome(1, commit=HEAD)]))
        self.assertEqual([HEAD], gh.compared)

    def test_the_command_line_posts_only_with_apply(self):
        with tempfile.TemporaryDirectory() as folder:
            path = pathlib.Path(folder, "o.json")
            path.write_text(json.dumps([outcome(1)]), encoding="utf-8")
            for extra, posts in (([], 0), (["--apply"], 1)):
                gh = FakeGh([thread(1)])
                self.assertEqual(0, pt.main(["reply", "7", str(path), "--repo", "o/r", *extra], gh=gh))
                self.assertEqual(posts, len(gh.replies))

    def test_one_failure_is_reported_and_the_rest_still_post(self):
        gh = FakeGh([thread(1), thread(2)])
        gh.fail_replies = {1}
        self.assertEqual(1, self.send(gh, [outcome(1), outcome(2), outcome(99)]))
        self.assertEqual(["T2"], gh.resolved)
        self.assertEqual(2, sum(line.startswith("FAIL") for line in self.lines))

    def test_bad_outcomes_are_refused_before_anything_is_read(self):
        bad = [{}, [1], [outcome(1, "declined")], [outcome(1, text=" ")], [outcome(1, commit="")],
               [outcome(1, commit="$(id)")], [outcome(True)], [outcome(1), outcome(1)],
               *([{**outcome(1, "answered"), "commit": value}] for value in (False, 0, []))]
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

    def test_matches_a_reviewer_by_check_name_when_the_app_is_shared(self):
        self.assertEqual(0, self.wait(FakeGh(runs=[check(slug="github-actions")]), "Kilo Code Review")[0])

    def test_an_app_with_several_checks_needs_the_check_named(self):
        build = {**check(run=9, slug="github-actions"), "name": "Build"}
        review = {**check(status="in_progress", conclusion=None, slug="github-actions"), "name": "Review"}
        with self.assertRaises(pt.InputError):
            self.wait(FakeGh(runs=[[build, review]]), "github-actions")
        self.assertEqual(4, self.wait(FakeGh(runs=[[build, review]]), "Review")[0])

    def test_an_unreadable_pull_request_ends_the_wait_at_once(self):
        def gh(*_):
            raise pt.GhError("gh: Not Found (HTTP 404)")
        arguments = ["wait", "7", "--repo", "o/r", "--reviewer", "kilo-code-bot", "--sha", HEAD]
        self.assertEqual(2, pt.main(arguments, gh=gh))

    def test_the_command_line_passes_the_ignored_run(self):
        arguments = ["wait", "7", "--repo", "o/r", "--reviewer", "kilo-code-bot", "--sha", HEAD,
                     "--timeout", "0", "--ignore-run", "5"]
        self.assertEqual(4, pt.main(arguments, gh=FakeGh(runs=[check(conclusion="failure", run=5)])))

    def test_newest_run_wins_across_pages(self):
        pages = [[check(conclusion="failure", run=5), check(run=1)], [check(run=9)]]
        code, answer = self.wait(FakeGh(runs=pages))
        self.assertEqual((0, 9), (code, answer["run"]))
        self.assertGreaterEqual(self.now, pt.SETTLE_SECONDS)

    def test_a_retry_is_not_answered_by_an_older_success(self):
        gh = FakeGh(runs=[[check(run=1), check(conclusion="failure", run=2)]])
        self.assertEqual(4, self.wait(gh, ignored=[2])[0])

    def test_a_review_restarted_while_settling_is_waited_for(self):
        newer = check(status="in_progress", conclusion=None, run=2)
        gh = FakeGh(runs=[check(run=1), newer, newer, check(run=2)])
        code, answer = self.wait(gh)
        self.assertEqual((0, 2), (code, answer["run"]))

    def test_neutral_is_finished(self):
        self.assertEqual(0, self.wait(FakeGh(runs=[check(conclusion="neutral")]))[0])

    def test_short_hash_is_bad_input_not_a_moved_head(self):
        with self.assertRaises(pt.InputError):
            self.wait(FakeGh(runs=[check()]), sha=HEAD[:9])

    def test_new_head_ends_the_wait(self):
        self.assertEqual(5, self.wait(FakeGh(runs=[check()]), sha="b" * 40)[0])

    def test_passing_outage_does_not_end_the_wait(self):
        self.assertEqual(0, self.wait(FakeGh(runs=[pt.GhError("HTTP 502"), check()]))[0])

    def test_a_finished_review_that_cannot_be_read_is_not_a_timeout(self):
        gh = FakeGh(runs=[check()])

        def failing(*args):
            if "reviewThreads" in " ".join(args):
                raise pt.GhError("HTTP 502")
            return gh(*args)
        code, answer = self.wait(failing)
        self.assertEqual((2, "unreadable", 1), (code, answer["result"], answer["run"]))

    def test_a_stuck_cursor_after_a_finished_review_is_unreadable_too(self):
        gh = FakeGh([thread(1)], runs=[check()])
        gh.stuck_cursor = True
        code, answer = self.wait(gh)
        self.assertEqual((2, "unreadable"), (code, answer["result"]))

    def test_a_push_while_the_review_settles_ends_the_wait(self):
        gh = FakeGh([thread(1)], runs=[check()])

        def pushed(*args):
            if "reviewThreads" in " ".join(args):
                gh.head = "b" * 40
            return gh(*args)
        self.assertEqual(5, self.wait(pushed)[0])

    def test_a_wait_that_cannot_pace_itself_is_refused(self):
        for extra in (["--interval", "0"], ["--interval", "-1"], ["--timeout", "-1"]):
            with self.subTest(extra=extra):
                arguments = ["wait", "7", "--repo", "o/r", "--reviewer", "kilo-code-bot", "--sha", HEAD, *extra]
                self.assertEqual(2, pt.main(arguments, gh=FakeGh(runs=[check()])))

    def test_a_review_that_finishes_at_the_deadline_is_still_given_time_to_settle(self):
        gh = FakeGh(runs=[check()])
        self.now = 0

        def sleep(seconds):
            self.now += seconds
        code, _ = pt.wait(request(gh), "kilo-code-bot", HEAD, 0, 30, clock=lambda: self.now, sleep=sleep)
        self.assertEqual((0, pt.SETTLE_SECONDS), (code, self.now))

    def test_polling_never_sleeps_past_the_deadline(self):
        self.now = 0

        def sleep(seconds):
            self.now += seconds
        pt.wait(request(FakeGh()), "kilo-code-bot", HEAD, 40, 30, clock=lambda: self.now, sleep=sleep)
        self.assertEqual(40, self.now)


class GhTests(unittest.TestCase):
    def test_a_missing_or_hung_gh_is_a_gh_error(self):
        for error in (FileNotFoundError("gh"), pt.subprocess.TimeoutExpired("gh", 60)):
            with self.subTest(error=error), unittest.mock.patch.object(pt.subprocess, "run", side_effect=error):
                self.assertRaises(pt.GhError, pt.run_gh, "api")

    def test_a_failed_gh_is_an_error_and_every_call_has_a_limit(self):
        failed = pt.subprocess.CompletedProcess([], 1, stdout="{}", stderr="boom")
        with unittest.mock.patch.object(pt.subprocess, "run", return_value=failed) as run:
            self.assertRaisesRegex(pt.GhError, "boom", pt.run_gh, "api")
        self.assertEqual(pt.GH_TIMEOUT_SECONDS, run.call_args.kwargs["timeout"])


if __name__ == "__main__":
    unittest.main()
