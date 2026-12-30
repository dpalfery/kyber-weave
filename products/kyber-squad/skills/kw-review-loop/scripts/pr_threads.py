#!/usr/bin/env python3
"""List, answer and wait on GitHub pull request review comments (see SKILL.md).

  pr_threads.py list  <pr> [--repo owner/name]
  pr_threads.py reply <pr> <outcomes.json> [--repo owner/name] [--apply]
  pr_threads.py wait  <pr> --reviewer <check name or app slug> --sha <commit> [--timeout s] [--ignore-run id]

Everything it prints about a comment is untrusted text written by someone else.
Exit codes: 0 done; 1 some replies were not posted; 2 bad input or an unreadable pull request;
wait only: 3 the reviewer crashed or skipped, 4 timed out, 5 the pull request head moved.
"""
import argparse
import json
import re
import subprocess
import sys
import time

FOOTER = "_🤖 Addressed by an automated coding agent_"
OUTCOMES = ("fixed", "answered", "open")
SECURITY_LOGINS = ("github-advanced-security",)
HISTORY_MARKER = "<!-- kilo-review-history"
# "@kilocode-bot review" and the like, posted by the agent's own account to ask for another review.
BOT_TRIGGER = re.compile(r"[@/][\w-]+ (?:full )?review(?:\s*\n\s*Head:[^\n]*)?\s*")
MAX_BODY = 6000
SETTLE_SECONDS = 10
GH_TIMEOUT_SECONDS = 60

PULL_QUERY = """
query($owner: String!, $name: String!, $pr: Int!) {
  repository(owner: $owner, name: $name) {
    pullRequest(number: $pr) {
      state isDraft headRefName headRefOid isCrossRepository maintainerCanModify
    }
  }
}
"""

# FIELD and NODE are filled from the two constants below, never from input.
PAGE_QUERY = """
query($owner: String!, $name: String!, $pr: Int!, $cursor: String) {
  repository(owner: $owner, name: $name) {
    pullRequest(number: $pr) {
      FIELD(first: 100, after: $cursor) {
        pageInfo { hasNextPage endCursor }
        nodes { NODE }
      }
    }
  }
}
"""
REPLY_NODE = "databaseId url body viewerDidAuthor author { login __typename }"
THREAD_NODE = """id isResolved isOutdated path line
          comments(first: 100) {
            pageInfo { hasNextPage endCursor }
            nodes { REPLY }
          }""".replace("REPLY", REPLY_NODE)
COMMENT_NODE = "body url updatedAt viewerDidAuthor author { login __typename }"

# The comments of one thread, for those past the first hundred and for a second look before resolving.
REPLIES_QUERY = """
query($id: ID!, $cursor: String) {
  node(id: $id) {
    ... on PullRequestReviewThread {
      comments(first: 100, after: $cursor) {
        pageInfo { hasNextPage endCursor }
        nodes { REPLY }
      }
    }
  }
}
""".replace("REPLY", REPLY_NODE)

RESOLVE = "mutation($id:ID!){resolveReviewThread(input:{threadId:$id}){thread{isResolved}}}"


class InputError(Exception):
    """Bad input, or a pull request that cannot be read. Nothing was posted."""


class GhError(Exception):
    """One gh call failed."""


def run_gh(*args):
    try:
        result = subprocess.run(["gh", *args], capture_output=True, text=True, encoding="utf-8",
                                timeout=GH_TIMEOUT_SECONDS)
    except (OSError, subprocess.TimeoutExpired) as error:
        raise GhError(f"gh did not run: {str(error)[:200]}") from error
    if result.returncode != 0:
        raise GhError(result.stderr.strip()[:300] or f"gh exited {result.returncode}")
    return result.stdout


def read_json(gh, *args):
    try:
        return json.loads(gh(*args))
    except json.JSONDecodeError as error:
        raise GhError(f"gh returned something that is not JSON: {error}") from error


def read_pages(field, fetch, cursor=None):
    """Every node of one GraphQL connection. fetch(cursor) returns the object that holds field."""
    found, seen = [], {cursor}
    while True:
        try:
            page = fetch(cursor)[field]
            found += page["nodes"]
            if not page["pageInfo"]["hasNextPage"]:
                return found
            cursor = page["pageInfo"]["endCursor"]
        except (KeyError, TypeError) as error:
            raise GhError(f"GitHub returned no readable {field}") from error
        if not cursor or cursor in seen:
            raise GhError(f"GitHub announced another page of {field} but gave no new cursor")
        seen.add(cursor)


class PullRequest:
    """One pull request, reached only through the gh callable it is given."""

    def __init__(self, gh, repo, number):
        self.gh, self.number = gh, number
        slug = (repo or gh("repo", "view", "--json", "nameWithOwner", "--jq", ".nameWithOwner")).strip()
        if not re.fullmatch(r"[\w.-]+/[\w.-]+", slug):
            raise InputError(f"--repo must be owner/name, got '{slug}'")
        self.repo = slug
        self.owner, self.name = slug.split("/")

    def query(self, text, cursor=None):
        # Values travel as GraphQL variables, never inside the query text.
        args = ["api", "graphql", "-f", f"query={text}", "-f", f"owner={self.owner}",
                "-f", f"name={self.name}", "-F", f"pr={self.number}"]
        if cursor:
            args += ["-f", f"cursor={cursor}"]
        node = read_json(self.gh, *args)
        for key in ("data", "repository", "pullRequest"):
            node = node.get(key) if isinstance(node, dict) else None
        if not isinstance(node, dict):
            raise InputError(f"pull request #{self.number} cannot be read in {self.repo}")
        return node

    def pages(self, field, node):
        text = PAGE_QUERY.replace("FIELD", field).replace("NODE", node)
        return read_pages(field, lambda cursor: self.query(text, cursor))

    def replies(self, thread_id, cursor=None):
        """One thread's comments from cursor on, or all of them without one."""
        def fetch(after):
            args = ["api", "graphql", "-f", f"query={REPLIES_QUERY}", "-f", f"id={thread_id}"]
            if after:
                args += ["-f", f"cursor={after}"]
            answer = read_json(self.gh, *args)
            return answer["data"]["node"]

        found = read_pages("comments", fetch, cursor)
        if not cursor and not found:
            raise GhError("GitHub returned a thread with no comments")
        return found

    def replies_after(self, thread):
        cursor = thread["comments"]["pageInfo"].get("endCursor")
        if not cursor:
            raise GhError("GitHub announced more comments on a thread but gave no cursor")
        return self.replies(thread["id"], cursor)

    def threads(self):
        found = self.pages("reviewThreads", THREAD_NODE)
        for thread in found:
            try:
                comments = thread["comments"]
                if not isinstance(comments["nodes"], list):
                    raise TypeError("comments are not a list")
                if comments["pageInfo"]["hasNextPage"]:
                    comments["nodes"] += self.replies_after(thread)
            except (KeyError, TypeError) as error:
                raise GhError("GitHub returned a thread with no readable comments") from error
        return [t for t in found if t["comments"]["nodes"]]

    def head(self):
        return read_json(self.gh, "api", f"repos/{self.repo}/pulls/{self.number}")["head"]["sha"]

    def contains(self, commit, head):
        """Whether commit is part of the pull request's pushed history."""
        try:
            answer = read_json(self.gh, "api", f"repos/{self.repo}/compare/{commit}...{head}")
        except GhError as error:
            if "HTTP 404" in str(error):
                return False
            raise  # an outage says nothing about the commit
        return answer.get("status") in ("ahead", "identical")


def login(comment):
    return (comment.get("author") or {}).get("login") or "ghost"


def is_bot(comment):
    return (comment.get("author") or {}).get("__typename") == "Bot"


def is_ours(comment):
    # The footer must be the last line: a person who quotes one of our replies is still a person.
    last_line = comment["body"].rstrip().rsplit("\n", 1)[-1].strip()
    return bool(comment.get("viewerDidAuthor")) and last_line == FOOTER


def has_human(thread):
    """A person took part. The account the agent uses counts too, unless the footer is there."""
    return any(not is_bot(c) and not is_ours(c) for c in thread["comments"]["nodes"])


def is_security(thread):
    return login(thread["comments"]["nodes"][0]) in SECURITY_LOGINS


def spoken(thread):
    """Our comments and people's. A bot's "noted" answers nothing."""
    return [c for c in thread["comments"]["nodes"] if is_ours(c) or not is_bot(c)]


def left_open(thread):
    """We spoke last and meant to leave it open. A reply whose resolve failed is not that."""
    said = spoken(thread)
    return bool(said) and is_ours(said[-1]) and not may_resolve(gist(said[-1]["body"])[0], thread)


def clip(text):
    text = text.split(HISTORY_MARKER)[0].strip()
    return text if len(text) <= MAX_BODY else text[:MAX_BODY] + "\n[cut: open the url for the rest]"


def outside_threads(request):
    """Text with no thread to answer in: bot summaries, people's comments, and our own answers."""
    comments, reviews = request.pages("comments", COMMENT_NODE), request.pages("reviews", COMMENT_NODE)
    # A later review need not repeat an earlier finding, so every review with text is listed.
    bot_reviews = [r for r in reviews if r["body"].strip()]
    others = [c for c in comments + reviews if not is_bot(c) and not is_ours(c) and c["body"].strip()]
    groups = {
        "summaries": [c for c in comments + bot_reviews if is_bot(c) and not is_ours(c)],
        "human_comments": [c for c in others
                           if not (c["viewerDidAuthor"] and BOT_TRIGGER.fullmatch(c["body"].strip()))],
        "our_comments": [c for c in comments + reviews if is_ours(c)],
    }
    return {name: [{"author": login(c), "updated": c["updatedAt"], "url": c["url"], "body": clip(c["body"])}
                   for c in group] for name, group in groups.items()}


def inventory(request):
    pull = request.query(PULL_QUERY)
    opened, answered = [], []
    for thread in request.threads():
        comments = thread["comments"]["nodes"]
        first = comments[0]
        ours = [c for c in comments if is_ours(c)]
        if thread["isResolved"]:
            # What was already argued, so a repeat of it is recognised instead of argued again.
            if ours and ours[-1]["body"].startswith(("Not changed: ", "Already fixed in ")):
                answered.append({"path": thread["path"], "line": thread["line"],
                                 "finding": " ".join(first["body"].split())[:200],
                                 "answer": ours[-1]["body"].replace(FOOTER, "").strip()})
            continue
        opened.append({
            "comment_id": first["databaseId"], "path": thread["path"], "line": thread["line"],
            "outdated": thread["isOutdated"], "author": login(first),
            "kind": "human" if has_human(thread) else "security" if is_security(thread) else "bot",
            "left_open_by_us": left_open(thread), "url": first["url"], "body": clip(first["body"]),
            "replies": [{"author": login(c), "url": c["url"], "body": clip(c["body"])} for c in comments[1:]],
        })
    return {
        "repo": request.repo, "pr": request.number, "state": pull["state"], "draft": pull["isDraft"],
        "branch": pull["headRefName"], "head": pull["headRefOid"], "fork": pull["isCrossRepository"],
        "maintainer_can_push": pull["maintainerCanModify"],
        "open_threads": opened, "answered_before": answered, **outside_threads(request),
    }


def load_outcomes(path):
    try:
        with open(path, encoding="utf-8") as handle:
            items = json.load(handle)
    except (OSError, ValueError) as error:
        raise InputError(f"cannot read {path}: {error}") from error
    if not isinstance(items, list):
        raise InputError(f"{path} must hold a JSON array")
    seen = set()
    for index, item in enumerate(items):
        where = f"{path}[{index}]"
        if not isinstance(item, dict):
            raise InputError(f"{where} must be an object")
        cid = item.get("comment_id")
        if isinstance(cid, bool) or not isinstance(cid, int) or cid <= 0:
            raise InputError(f"{where}.comment_id must be a positive integer")
        if cid in seen:
            raise InputError(f"{where}.comment_id {cid} is listed twice")
        seen.add(cid)
        if item.get("outcome") not in OUTCOMES:
            raise InputError(f"{where}.outcome must be one of {', '.join(OUTCOMES)}")
        if not isinstance(item.get("text"), str) or not item["text"].strip():
            raise InputError(f"{where}.text must be a non-empty string")
        commit = "" if item.get("commit") is None else item["commit"]
        if not isinstance(commit, str) or (commit and not re.fullmatch(r"[0-9a-f]{7,40}", commit)):
            raise InputError(f"{where}.commit must be a commit hash")
        if item["outcome"] == "fixed" and not commit:
            raise InputError(f"{where}.commit is required for 'fixed'")
        item["commit"] = commit
    return items


def commit_link(repo, item):
    return f"[`{item['commit'][:9]}`](https://github.com/{repo}/commit/{item['commit']})"


def reply_body(repo, item):
    text = " ".join(item["text"].split())
    if item["outcome"] == "fixed":
        text = f"Fixed in {commit_link(repo, item)}: {text}"
    elif item["outcome"] == "answered":
        text = f"Already fixed in {commit_link(repo, item)}: {text}" if item["commit"] else f"Not changed: {text}"
    else:  # a recommendation may itself start "Not changed: ", which gist() would read as an answer
        text = f"Needs a decision: {text}"
    return f"{text}\n\n{FOOTER}"


def already_said(thread, body):
    """Since a person last spoke: the same words are there, or our last word has the same outcome."""
    since = []
    for c in spoken(thread):
        since = [*since, c] if is_ours(c) else []
    if any(c["body"].strip() == body for c in since):
        return True
    outcome, commit = gist(body)
    if not since:
        return False
    before, cited = gist(since[-1]["body"])
    return before == outcome and bool(commit) == bool(cited) and (
        commit.startswith(cited) or cited.startswith(commit))  # one commit, cited at two lengths


def gist(body):
    """The outcome and commit one of our replies recorded."""
    match = re.match(r"(Already fixed|Fixed) in \[`(\w+)`\]", body)
    if match:
        return ("fixed" if match.group(1) == "Fixed" else "answered"), match.group(2)
    return ("answered" if body.startswith("Not changed: ") else "open"), ""


def may_resolve(outcome, thread):
    """People resolve their own threads, and only a fix closes a security finding."""
    if outcome == "open" or has_human(thread):
        return False
    return outcome == "fixed" or not is_security(thread)


def reply(request, items, apply, out=print):
    # Read once, before the loop: one inventory serves every reply.
    threads = {t["comments"]["nodes"][0]["databaseId"]: t for t in request.threads()}
    head = request.head()
    for commit in sorted({i["commit"] for i in items if i["commit"]}):
        if not request.contains(commit, head):
            raise InputError(f"commit {commit} is not on the pull request; push it first")
    failed = 0
    for item in items:
        cid, thread = item["comment_id"], threads.get(item["comment_id"])
        if thread is None:
            out(f"FAIL {cid}: no such thread on this pull request")
            failed += 1
            continue
        if thread["isResolved"]:
            out(f"SKIP {cid}: already resolved")
            continue
        body = reply_body(request.repo, item)
        posted = already_said(thread, body)
        resolve = may_resolve(item["outcome"], thread)
        if apply:
            try:
                if not posted:
                    request.gh("api", f"repos/{request.repo}/pulls/{request.number}/comments/{cid}/replies",
                               "-f", f"body={body}")
                if resolve:  # a person may have joined since the threads were read
                    resolve = may_resolve(item["outcome"],
                                          {**thread, "comments": {"nodes": request.replies(thread["id"])}})
                if resolve:
                    done = read_json(request.gh, "api", "graphql", "-f", f"query={RESOLVE}",
                                     "-f", f"id={thread['id']}")
                    if not done["data"]["resolveReviewThread"]["thread"]["isResolved"]:
                        raise GhError("GitHub did not resolve the thread")
            except (GhError, KeyError, TypeError) as error:
                out(f"FAIL {cid}: {error}")
                failed += 1
                continue
        action = "already replied" if posted else "reply"
        out(f"{'DONE' if apply else 'DRY '} {cid} {item['outcome']}: {action}, "
            f"{'resolve' if resolve else 'leave open'}: {body.splitlines()[0][:140]}")
    out(f"{'applied' if apply else 'dry run, nothing posted'}: {len(items) - failed} ok, {failed} failed")
    return 1 if failed else 0


def reviewer_run(request, reviewer, sha, ignored):
    """The reviewer's newest check on the commit, matched by app or by check name."""
    runs, page = [], 1
    while True:
        answer = read_json(request.gh, "api",
                           f"repos/{request.repo}/commits/{sha}/check-runs?per_page=100&page={page}")
        runs += answer["check_runs"]
        if not answer["check_runs"] or len(runs) >= answer["total_count"]:
            break
        page += 1
    mine = [r for r in runs if r["name"] == reviewer]
    if not mine:
        mine = [r for r in runs if (r.get("app") or {}).get("slug") == reviewer]
        names = sorted({r["name"] for r in mine})
        if len(names) > 1:
            raise InputError(f"{reviewer} publishes several checks; pass one as --reviewer: {', '.join(names)}")
    # Only a run newer than the crashed ones: an older success on the same commit is not the retry.
    mine = [r for r in mine if r["id"] > max(ignored, default=0)]
    return max(mine, key=lambda r: r["id"], default=None)


def wait(request, reviewer, sha, timeout, interval, ignored=(), clock=time.monotonic, sleep=time.sleep):
    """Wait for one review of one commit. 'finished' never means the review found nothing."""
    if not re.fullmatch(r"[0-9a-f]{40}", sha):
        raise InputError("--sha must be the full 40-character commit hash")
    if interval < 1 or timeout < 0:
        raise InputError("--interval must be at least 1 and --timeout at least 0")
    reviewer = re.sub(r"\[bot\]$", "", reviewer)
    request.head()  # outside the loop: a missing gh or pull request is not worth waiting for
    deadline, note = clock() + timeout, "the reviewer never started"
    moved = {"result": "moved", "note": "the pull request has a newer commit"}
    unread = None  # the run that finished, while its findings cannot be read
    while True:
        try:
            if request.head() != sha:
                return 5, moved
            run = reviewer_run(request, reviewer, sha, ignored)
            if run and run["status"] == "completed":
                finished = run["conclusion"] in ("success", "neutral")
                result = {"result": "finished" if finished else "crashed", "run": run["id"],
                          "conclusion": run["conclusion"]}
                if not finished:
                    return 3, result
                unread = run["id"]
                sleep(SETTLE_SECONDS)  # the summary can land seconds after the check
                result["findings"] = inventory(request)
                if request.head() != sha:  # those findings may be about the newer commit
                    return 5, moved
                if (reviewer_run(request, reviewer, sha, ignored) or run)["id"] == run["id"]:
                    return 0, result
                unread, note = None, "a newer review of this commit started"
            else:
                note = "the review is still running" if run else "the reviewer never started"
        except GhError as error:
            note = f"last read failed: {error}"  # a passing outage must not end the wait
        remaining = deadline - clock()
        if remaining <= 0:
            if unread:  # not a timeout: asking for another review would not help
                return 2, {"result": "unreadable", "run": unread, "note": note}
            return 4, {"result": "timeout", "note": note}
        sleep(min(interval, remaining))


def parse(argv):
    parser = argparse.ArgumentParser(description="List, answer and wait on review comments.")
    commands = parser.add_subparsers(dest="command", required=True)
    for name in ("list", "reply", "wait"):
        command = commands.add_parser(name)
        command.add_argument("pr", type=int)
        command.add_argument("--repo", help="owner/name; defaults to the current checkout")
        if name == "reply":
            command.add_argument("outcomes")
            command.add_argument("--apply", action="store_true", help="post; the default is a dry run")
        if name == "wait":
            command.add_argument("--reviewer", required=True, help="the bot's check name or app slug")
            command.add_argument("--sha", required=True, help="the full hash of the pushed head")
            command.add_argument("--timeout", type=int, default=1200)
            command.add_argument("--interval", type=int, default=30)
            command.add_argument("--ignore-run", type=int, action="append", default=[],
                                 help="a crashed run already reported")
    return parser.parse_args(argv)


def main(argv, gh=run_gh):
    for stream in (sys.stdout, sys.stderr):  # a Windows pipe defaults to cp1252, which lacks the footer's emoji
        if hasattr(stream, "reconfigure"):
            stream.reconfigure(encoding="utf-8")
    options = parse(argv)
    try:
        items = load_outcomes(options.outcomes) if options.command == "reply" else None
        request = PullRequest(gh, options.repo, options.pr)
        if options.command == "reply":
            return reply(request, items, options.apply)
        if options.command == "list":
            code, answer = 0, inventory(request)
        else:
            code, answer = wait(request, options.reviewer, options.sha, options.timeout,
                                options.interval, options.ignore_run)
        print(json.dumps(answer, ensure_ascii=False, indent=1))
        return code
    except (InputError, GhError) as error:
        print(f"pr_threads: {error}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
