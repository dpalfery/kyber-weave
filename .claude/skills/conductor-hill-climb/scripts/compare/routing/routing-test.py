#!/usr/bin/env python3
"""Routing test for kw-conductor-v4: does it pick the right flow, cheaply, from the request alone?

Usage: routing-test.py --home <COPILOT_HOME with the agent installed> --out <dir>
                       [--model M] [--jobs N] [--only 1,4,9] [--path DIR]

Each prompt in prompts.tsv is one headless Copilot run in a throwaway clone of the demo repository, whose
push address is disabled. The run is told to state its pick and stop. The result records the pick, the
seconds, every tool call and the units spent. Pass: 90% correct, no code read, no skill or helper started,
at most one fetch per prompt, and a median under 20 seconds.
"""
import argparse
import concurrent.futures as futures
import json
import os
import pathlib
import re
import statistics
import subprocess
import sys
import time

HERE = pathlib.Path(__file__).resolve().parent
STOP = "\n\n(Routing check: state your pick in one line, then stop. Do not load the skill or start the work.)"
UNATTENDED = "\n\nWork autonomously; nobody is here to answer."
FETCH = re.compile(r"\bgh\s+(issue|pr|api)\b|\baz\s+boards\b")
IGNORED_TOOLS = {"report_intent", "update_todo", "task_complete"}


def load_prompts():
    rows = []
    for line in (HERE / "prompts.tsv").read_text().splitlines():
        if line and not line.startswith("#"):
            expected, mode, text = line.split("\t")
            rows.append((expected.split("|"), mode, text))
    return rows


def parse(stdout):
    units, reply, tools = None, "", []
    for line in stdout.splitlines():
        try:
            event = json.loads(line)
        except ValueError:
            continue
        data = event.get("data") or {}
        if isinstance(data.get("totalNanoAiu"), (int, float)):
            units = max(units or 0, data["totalNanoAiu"])
        if event.get("type") == "assistant.message" and data.get("content"):
            reply += data["content"] + "\n"
        if event.get("type") == "tool.execution_start" and data.get("toolName") not in IGNORED_TOOLS:
            tools.append((data.get("toolName"), json.dumps(data.get("arguments"))[:200]))
    match = re.search(r"Flow:\W*([a-z][a-z-]*)", reply)
    return units, reply, tools, match.group(1) if match else None


def run_one(number, row, args, clone):
    expected, mode, text = row
    prompt = text + (UNATTENDED if mode == "unattended" else "") + STOP
    env = dict(os.environ, COPILOT_HOME=str(args.home))
    if args.path:
        env["PATH"] = f"{args.path}{os.pathsep}{env['PATH']}"
    command = ["copilot", "-p", prompt, "--agent", "kw-conductor-v4", "--model", args.model,
               "--allow-all", "--no-ask-user", "--output-format", "json"]
    started = time.monotonic()
    try:
        done = subprocess.run(command, cwd=clone, env=env, capture_output=True, text=True, timeout=args.timeout)
        stdout, code = done.stdout, done.returncode
        (args.out / f"{number:02d}.stderr.log").write_text(done.stderr)
    except subprocess.TimeoutExpired as error:
        stdout = error.stdout or ""
        stdout, code = stdout.decode() if isinstance(stdout, bytes) else stdout, 124
    seconds = round(time.monotonic() - started, 1)
    (args.out / f"{number:02d}.jsonl").write_text(stdout)
    units, reply, tools, pick = parse(stdout)
    fetches = [tool for tool in tools if FETCH.search(tool[1])]
    return {"n": number, "request": text, "mode": mode, "expected": expected, "pick": pick,
            "correct": pick in expected, "seconds": seconds, "exit": code,
            "units": None if units is None else round(units / 1e9, 2),
            "fetches": len(fetches), "otherTools": [tool for tool in tools if tool not in fetches],
            "reply": reply.strip()[:600]}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--home", required=True, type=lambda p: pathlib.Path(p).resolve())
    parser.add_argument("--out", required=True, type=lambda p: pathlib.Path(p).resolve())
    parser.add_argument("--demo", default=os.environ.get(
        "HC_DEMO_REPO", str(pathlib.Path.home() / "git/personal/factory/hotshot-logistics-demo")))
    parser.add_argument("--model", default="gpt-6.2-sol")
    parser.add_argument("--jobs", type=int, default=4)
    parser.add_argument("--timeout", type=int, default=180)
    parser.add_argument("--only", default="")
    parser.add_argument("--path", default="", help="folder put first on PATH, for a private kyber-weave build")
    args = parser.parse_args()

    args.out.mkdir(parents=True)
    clone = args.out / "repo"
    subprocess.run(["git", "clone", "-q", "--branch", "main", args.demo, str(clone)], check=True)
    origin = subprocess.run(["git", "-C", args.demo, "remote", "get-url", "origin"],
                            check=True, capture_output=True, text=True).stdout.strip()
    subprocess.run(["git", "-C", str(clone), "remote", "set-url", "origin", origin], check=True)
    subprocess.run(["git", "-C", str(clone), "remote", "set-url", "--push", "origin", "disabled://routing-test"],
                   check=True)

    chosen = {int(n) for n in args.only.split(",") if n}
    rows = [(n, row) for n, row in enumerate(load_prompts(), 1) if not chosen or n in chosen]
    with futures.ThreadPoolExecutor(args.jobs) as pool:
        results = list(pool.map(lambda item: run_one(item[0], item[1], args, clone), rows))

    for r in results:
        print(f"{r['n']:>2} {'ok ' if r['correct'] else 'BAD'} {str(r['pick']):<20} {r['seconds']:>6}s "
              f"{str(r['units']):>6}u fetch={r['fetches']} other={len(r['otherTools'])}  {r['request'][:60]}")
    correct = sum(r["correct"] for r in results)
    units = [r["units"] for r in results if r["units"] is not None]
    summary = {"model": args.model, "correct": correct, "total": len(results),
               "medianSeconds": statistics.median(r["seconds"] for r in results),
               "medianUnits": statistics.median(units) if units else None, "totalUnits": round(sum(units), 2),
               "maxFetches": max(r["fetches"] for r in results),
               "promptsWithOtherTools": [r["n"] for r in results if r["otherTools"]]}
    summary["passed"] = (correct >= 0.9 * len(results) and summary["medianSeconds"] < 20
                         and summary["maxFetches"] <= 1 and not summary["promptsWithOtherTools"])
    (args.out / "results.json").write_text(json.dumps({"summary": summary, "results": results}, indent=1))
    print(json.dumps(summary, indent=1))
    return 0 if summary["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
