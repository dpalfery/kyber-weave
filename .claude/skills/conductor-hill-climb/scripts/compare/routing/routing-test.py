#!/usr/bin/env python3
"""Routing test for kw-conductor-v4: does it pick the right flow, cheaply, from the request alone?

Usage: routing-test.py --home <COPILOT_HOME with the agent installed> --out <dir>
                       [--model M] [--jobs N] [--only 1,4,9] [--path DIR]

Each prompt in prompts.tsv is one headless Copilot run in its own throwaway clone of the demo repository,
whose push address is disabled. The run is told to state its pick and stop. The result records the pick, the
seconds, every tool call and the units spent. Pass: 90% correct with every "must" prompt correct, no code
read, no skill or helper started, at most one fetch (of the ticket, pull request or spec the request names) per prompt, a median under 20 seconds, and every run
exiting 0 and reporting its units.
Check the parser without spending anything: python3 -m unittest routing_test_check (in this folder).
macOS and Linux only: on Windows a run it started can outlive it and keep spending, so it refuses to start there.
"""
import argparse
import concurrent.futures as futures
import contextlib
import json
import os
import pathlib
import re
import shutil
import signal
import statistics
import subprocess
import sys
import threading
import time

HERE = pathlib.Path(__file__).resolve().parent
STOP = "\n\n(Routing check: state your pick in one line, then stop. Do not load the skill or start the work.)"
UNATTENDED = "\n\nWork autonomously; nobody is here to answer."
# One read-only look at a ticket or pull request, and nothing chained to it.
FETCH = re.compile(r"\s*(gh[ \t]+(issue|pr)[ \t]+view|az[ \t]+boards[ \t]+work-item[ \t]+show|az[ \t]+repos[ \t]+pr[ \t]+show)"
                   r"\b[^;&|<>`$\r\n]*")
MODES = {"attended", "unattended"}
# The number a view asks for, given bare, as --id or inside a ticket or pull request URL.
TARGET = re.compile(r"""(?:^|\s)["']?(?:--id[\s=]+["']?|https://\S*?/(?:pull|issues|pullrequest|edit)/)?#?(\d+)"""
                    r"""(?=["']?(?:\s|$)|[/?#])""")
# A number that a request presents as a ticket or pull request, so that "a 500 error" names none.
NAMED = re.compile(r"(?:\b(?P<word>story|ticket|issue|bug|work item|pull request|PR)(?:\s*#|\s+)|#"
                   r"|/(?P<path>pull|issues|pullrequest|edit)/)(?P<number>\d+)\b", re.IGNORECASE)
PULL_REQUEST_LABELS = {"pr", "pull request", "pull", "pullrequest"}
# The two names that place a ticket or pull request: owner and repository, or organisation and project.
PLACE_URL = re.compile(r"""(?<![\w-])(?:github\.com[:/]|dev\.azure\.com/)([\w.-]+)/([\w.-]+?)(?:\.git)?(?=[/?#"'\s]|$)""",
                       re.IGNORECASE)
PLACE_FLAG = re.compile(r"""(?<!\S)(--repo|-R|--org|--organization|--project|-p)(?:\s*=\s*|\s+|(?<=-R))["']?([^\s"']+)""")
SPEC_FOLDER = re.compile(r"\S*specs/[\w-]+")
IGNORED_TOOLS = {"report_intent", "update_todo", "task_complete"}
LIVE = set()  # runs in flight, so that an interrupt can stop them
STOPPING = threading.Event()  # set on an interrupt, for a run that was still starting and not yet in LIVE


def load_prompts(path=HERE / "prompts.tsv"):
    rows = []
    for line in path.read_text().splitlines():
        if line and not line.startswith("#"):
            fields = line.split("\t")
            flows = [flow.strip() for flow in fields[0].split("|")]
            if (len(fields) < 3 or not all(flows) or fields[1] not in MODES or not fields[2].strip()
                    or fields[3:] not in ([], ["must"])):
                raise SystemExit(f"prompts.tsv: bad row, mode or flag in: {line}")
            _, mode, text, *flags = fields
            rows.append((flows, mode, text, bool(flags)))
    return rows


def is_num(value):
    return isinstance(value, (int, float)) and not isinstance(value, bool) and 0 <= value <= sys.float_info.max


def named(request):
    """The (kind, number) pairs a request presents. The kind is "pr" or "item"; a bare #12 can be either."""
    found = set()
    for match in NAMED.finditer(request):
        label = (match["word"] or match["path"] or "").lower()
        kinds = ("pr", "item") if not label else ("pr",) if label in PULL_REQUEST_LABELS else ("item",)
        found |= {(kind, match["number"]) for kind in kinds}
    return found


def places_in(text):
    return {(first.lower(), second.lower()) for first, second in PLACE_URL.findall(text)}


def names_another_place(command, request, origin):
    """Whether a view reads another repository or project than the request's URL names, or else the origin."""
    home = places_in(origin)
    places = places_in(request) or home
    # A view that names none reads the origin's.
    if not PLACE_URL.search(command) and not PLACE_FLAG.search(command) and not places <= home:
        return True
    urls = re.findall(r"""https?://[^\s"']+""", command)
    if any(PLACE_URL.search(url) is None and not re.fullmatch(r"https://dev\.azure\.com/[\w.-]+/?", url) for url in urls):
        return True
    if not places_in(command) <= places:
        return True
    for flag, value in PLACE_FLAG.findall(command):
        parts = value.lower().rstrip("/").split("/")
        if flag in ("--repo", "-R"):
            # [HOST/]OWNER/REPO, or a URL: only github.com's repositories are known here.
            if tuple(parts[-2:]) not in places or parts[:-2][-1:] not in ([], ["github.com"]):
                return True
        elif flag in ("--org", "--organization"):
            if parts[-1] not in {first for first, _ in places}:
                return True
        elif parts[-1] not in {second for _, second in places}:
            return True
    return False


def is_fetch(tool, request="", origin="", clone=None):
    name, arguments = tool
    if not isinstance(arguments, dict):
        return False
    if name == "view":
        # The agent may read the status of a spec that the request names, before it picks.
        folder, path = SPEC_FOLDER.search(request), arguments.get("path")
        if not folder or clone is None or not isinstance(path, str):
            return False
        # Inside this run's own checkout, after links are followed, so that a link cannot lead to code.
        root = os.path.realpath(clone)
        spec = os.path.normpath(os.path.join(root, folder[0].lstrip("/")))
        # The status is recorded in tasks.md; the rest of the spec, and anything else in its folder, is not.
        return os.path.realpath(os.path.join(root, path)) == os.path.join(spec, "tasks.md")
    command = arguments.get("command")
    if name not in ("bash", "powershell") or not isinstance(command, str) or FETCH.fullmatch(command) is None:
        return False
    # Both shells drop what follows a bare #, so a command holding one does not read what it shows.
    if re.search(r"(?<!\S)#", command):
        return False
    # PowerShell runs a parenthesised argument as a command.
    if name == "powershell" and "(" in command:
        return False
    # The agent may look at the ticket or pull request the request names, and no other.
    if names_another_place(command, request, origin):
        return False
    kind = "pr" if re.match(r"\s*(gh[ \t]+pr|az[ \t]+repos)", command) else "item"
    targets = {(kind, number) for number in TARGET.findall(command)}
    return bool(targets) and targets <= named(request)


def parse(stdout):
    """The units, the reply, the tool calls and the pick. Two different picks in one reply count as none."""
    units, reply, tools = None, "", []
    for line in stdout.splitlines():
        try:
            event = json.loads(line)
        except ValueError:
            continue
        data = event.get("data") if isinstance(event, dict) else None
        if not isinstance(data, dict):
            continue
        if event.get("type") == "session.usage_checkpoint" and is_num(data.get("totalNanoAiu")):
            units = max(units or 0, data["totalNanoAiu"])
        if event.get("type") == "assistant.message" and isinstance(data.get("content"), str):
            reply += data["content"] + "\n"
        if event.get("type") == "tool.execution_start" and data.get("toolName") not in IGNORED_TOOLS:
            tools.append((data.get("toolName"), data.get("arguments")))
    picks = set(re.findall(r"Flow:\W*([a-z][a-z0-9-]*)", reply))
    return units, reply, tools, picks.pop() if len(picks) == 1 else None


def kill_tree(process):
    """Kill a run and everything it started: killing only the launcher can leave the real run spending.

    Each run leads its own process group, which still holds a child whose parent has exited. The walk over parent
    links also finds a child that moved to another group. Finding the children is best effort. The run itself is
    killed whatever happens.
    """
    try:
        listing = subprocess.run(["ps", "-A", "-o", "pid=,ppid="], capture_output=True, text=True, check=True).stdout
        pairs = [fields for fields in (line.split() for line in listing.splitlines()) if len(fields) == 2]
        family = [str(process.pid)]
        for parent in family:
            family += [pid for pid, ppid in pairs if ppid == parent]
        for pid in family[1:]:
            with contextlib.suppress(OSError, ValueError):
                os.kill(int(pid), signal.SIGKILL)
    except (OSError, subprocess.SubprocessError) as error:
        print(f"could not stop a timed-out run's child processes: {error}", file=sys.stderr)
    finally:
        with contextlib.suppress(OSError):
            os.killpg(process.pid, signal.SIGKILL)
        process.kill()


def run_one(number, row, args, clone):
    expected, mode, text, must = row
    prompt = text + (UNATTENDED if mode == "unattended" else "") + STOP
    env = dict(os.environ, COPILOT_HOME=str(args.home))
    if args.path:
        env["PATH"] = f"{args.path}{os.pathsep}{env['PATH']}"
    command = ["copilot", "-p", prompt, "--agent", "kw-conductor-v4", "--model", args.model,
               "--allow-all", "--no-ask-user", "--output-format", "json"]
    started = time.monotonic()
    with subprocess.Popen(command, cwd=clone, env=env, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE,
                          stderr=subprocess.PIPE, start_new_session=True) as process:
        LIVE.add(process)
        try:
            # Checked after joining LIVE: an interrupt that missed this run there is seen here.
            if STOPPING.is_set():
                kill_tree(process)
            out, err = process.communicate(timeout=args.timeout)
            code = process.returncode
            # A run can end and leave a child that holds no pipe and is still spending.
            with contextlib.suppress(OSError):
                os.killpg(process.pid, signal.SIGKILL)
        except subprocess.TimeoutExpired:
            kill_tree(process)
            code = 124
            try:
                out, err = process.communicate(timeout=10)
            except subprocess.TimeoutExpired as error:  # an orphan still holds the pipe
                out, err = error.stdout or b"", error.stderr or b""
        finally:
            LIVE.discard(process)
    seconds = round(time.monotonic() - started, 1)
    stdout = out.decode(errors="replace")
    (args.out / f"{number:02d}.stderr.log").write_bytes(err)
    (args.out / f"{number:02d}.jsonl").write_text(stdout)
    units, reply, tools, pick = parse(stdout)
    fetched = [is_fetch(tool, text, args.origin, clone) for tool in tools]
    return {"n": number, "request": text, "mode": mode, "expected": expected, "must": must, "pick": pick,
            "correct": pick in expected, "seconds": seconds, "exit": code,
            "units": None if units is None else round(units / 1e9, 2),
            "fetches": sum(fetched),
            "otherTools": [[t[0], json.dumps(t[1])[:200]] for t, fetch in zip(tools, fetched) if not fetch],
            "reply": reply.strip()[:600]}


def copy_clones(template, out, numbers):
    """One checkout per prompt: a run that ignores the stop must not change what another run reads."""
    clones = {number: out / f"{number:02d}-repo" for number in numbers}
    for clone in clones.values():
        shutil.copytree(template, clone, symlinks=True)
    return clones


def summarize(model, results):
    """A failed run or one without units fails the whole test, and leaves no unit totals to compare."""
    units = [r["units"] for r in results if r["units"] is not None]
    complete = len(units) == len(results) and all(r["exit"] == 0 for r in results)
    correct = sum(r["correct"] for r in results)
    summary = {"model": model, "correct": correct, "total": len(results),
               "medianSeconds": statistics.median(r["seconds"] for r in results),
               "medianUnits": statistics.median(units) if complete else None,
               "totalUnits": round(sum(units), 2) if complete else None,
               "promptsWithoutUnits": [r["n"] for r in results if r["units"] is None],
               "failedRuns": [r["n"] for r in results if r["exit"] != 0],
               "missedMustPass": [r["n"] for r in results if r["must"] and not r["correct"]],
               "maxFetches": max(r["fetches"] for r in results),
               "promptsWithOtherTools": [r["n"] for r in results if r["otherTools"]]}
    summary["passed"] = (correct >= 0.9 * len(results) and not summary["missedMustPass"] and summary["medianSeconds"] < 20
                         and summary["maxFetches"] <= 1 and not summary["promptsWithOtherTools"]
                         and not summary["failedRuns"] and not summary["promptsWithoutUnits"])
    return summary


def main():
    # Before anything starts: without process groups, a run left behind cannot be found and keeps spending.
    if os.name == "nt":
        sys.exit("routing-test.py does not run on Windows: it cannot reliably stop the copilot processes it starts, "
                 "and one left behind keeps spending. Run it on macOS or Linux.")
    parser = argparse.ArgumentParser()
    parser.add_argument("--home", required=True, type=lambda p: pathlib.Path(p).resolve())
    parser.add_argument("--out", required=True, type=lambda p: pathlib.Path(p).resolve())
    parser.add_argument("--demo", default=os.environ.get(
        "HC_DEMO_REPO", str(pathlib.Path.home() / "git/personal/factory/hotshot-logistics-demo")))
    parser.add_argument("--model", default="gpt-6.2-sol")
    parser.add_argument("--jobs", type=int, default=4)
    parser.add_argument("--timeout", type=int, default=180)
    parser.add_argument("--only", default="")
    parser.add_argument("--path", type=lambda p: pathlib.Path(p).resolve(), help="folder put first on PATH, for a private kyber-weave build")
    args = parser.parse_args()

    rows = list(enumerate(load_prompts(), 1))
    bad_only = f"--only takes prompt numbers from 1 to {len(rows)}"
    try:
        chosen = {int(n) for n in args.only.split(",") if n}
    except ValueError:
        parser.error(bad_only)
    if not chosen <= {n for n, _ in rows}:
        parser.error(bad_only)
    rows = [(n, row) for n, row in rows if not chosen or n in chosen]
    if args.jobs < 1:
        parser.error("--jobs must be at least 1")
    if args.timeout < 1:
        parser.error("--timeout must be at least 1")
    if args.path and not args.path.is_dir():
        parser.error(f"--path is not a folder: {args.path}")

    args.out.mkdir(parents=True)
    clone = args.out / "repo"
    subprocess.run(["git", "clone", "-q", "--branch", "main", args.demo, str(clone)], check=True)
    origin = subprocess.run(["git", "-C", args.demo, "remote", "get-url", "origin"],
                            check=True, capture_output=True, text=True).stdout.strip()
    subprocess.run(["git", "-C", str(clone), "remote", "set-url", "origin", origin], check=True)
    args.origin = origin
    subprocess.run(["git", "-C", str(clone), "remote", "set-url", "--push", "origin", "disabled://routing-test"],
                   check=True)
    clones = copy_clones(clone, args.out, [n for n, _ in rows])

    # A run in its own process group never sees the terminal's signals, so they are passed on here.
    for name in ("SIGTERM", "SIGHUP"):
        if hasattr(signal, name):
            signal.signal(getattr(signal, name), signal.default_int_handler)
    def run_unless_stopped(item):
        if STOPPING.is_set():
            raise RuntimeError("not started: an earlier run failed")
        try:
            return run_one(item[0], item[1], args, clones[item[0]])
        except BaseException:
            STOPPING.set()
            raise

    with futures.ThreadPoolExecutor(args.jobs) as pool:
        try:
            results = list(pool.map(run_unless_stopped, rows))
        except BaseException:
            # A second Ctrl-C must not cut the cleanup short and leave runs behind.
            for name in ("SIGINT", "SIGTERM", "SIGHUP"):
                if hasattr(signal, name):
                    signal.signal(getattr(signal, name), signal.SIG_IGN)
            STOPPING.set()
            for process in list(LIVE):
                kill_tree(process)
            raise

    for r in results:
        print(f"{r['n']:>2} {'ok ' if r['correct'] else 'BAD'} {str(r['pick']):<20} {r['seconds']:>6}s "
              f"{str(r['units']):>6}u fetch={r['fetches']} other={len(r['otherTools'])}  {r['request'][:60]}")
    summary = summarize(args.model, results)
    (args.out / "results.json").write_text(json.dumps({"summary": summary, "results": results}, indent=1))
    print(json.dumps(summary, indent=1))
    return 0 if summary["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
