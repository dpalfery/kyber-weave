#!/usr/bin/env python3
"""Compare the draft cheap reviewer with a plain review prompt on past changes with known bugs.

Usage: review_eval.py prepare [case-id ...]
       review_eval.py run <v2|plain> <case-id> [run-number]
       review_eval.py report

Set KW_REVIEW_EVAL to the work folder. Repositories come from HC_KW_REPO and HC_DEMO_REPO, saved
demo prompts from HC_COMPARE_RUNS. Both reviewers get the same model, tools and starting commit,
and neither has a shell, so later commits stay out of reach.
"""
import fcntl, json, os, pathlib, re, shutil, statistics, subprocess, sys, time

HERE = pathlib.Path(__file__).resolve().parent
WORK = pathlib.Path(os.environ["KW_REVIEW_EVAL"]).resolve()
REPOS = {"kw": pathlib.Path(os.environ.get("HC_KW_REPO", HERE.parents[4])),
         "demo": pathlib.Path(os.environ.get("HC_DEMO_REPO", pathlib.Path.home() / "git/personal/factory/hotshot-logistics-demo"))}
PROMPTS = pathlib.Path(os.environ.get("HC_COMPARE_RUNS", pathlib.Path.home() / "git/personal/claude/hill-climb-compare/runs"))
MODEL = os.environ.get("HC_TEST_MODEL", "gpt-6.1-terra")
BUDGET = float(os.environ.get("KW_REVIEW_BUDGET", "250"))
RESERVE = float(os.environ.get("KW_REVIEW_RESERVE", "30"))  # held back for each launch still running
CASES = {c["id"]: c for c in json.loads((HERE / "cases.json").read_text())["cases"]}
CHARTERS = HERE.parents[4] / "products/kyber-squad/skills/code-review/references/lenses"

# Checklist triggers: patterns looked for in added lines of code files.
TRIGGERS = {
    "security": r"Process\.Start|ProcessStartInfo|ResolveLinkTarget|LinkTarget|ResolveLinks|Path\.Combine\(|innerHTML",
    "authz-tenancy": r"\[Authorize|\[AllowAnonymous|\[Http(Get|Post|Put|Delete|Patch)",
    "performance": r"\bSELECT\b|\bDELETE FROM\b|\bINSERT (OR \w+ )?INTO\b",
    "blast-radius-revertibility": r"CREATE TABLE|ALTER TABLE|SchemaVersion",
}
TECH = {".cs": [2, 3, 5, 6, 7, 9, 10, 12, 14, 15, 16], ".tsx": [1, 2, 8, 16], ".ts": [1, 2, 8, 16]}
ALWAYS = [1, 3, 10, 11]


def git(repo, *args):
    return subprocess.run(["git", "-C", str(repo), *args], check=True, capture_output=True, text=True, errors="replace").stdout


def rules_for(clone, base, files):
    """The general review rules plus the numbered sections that match the changed files."""
    try:
        text = git(clone, "show", f"{base}:REVIEW.md")
    except subprocess.CalledProcessError:
        return "This repository has no REVIEW.md. Follow its AGENTS.md.\n"
    wanted = set(ALWAYS)
    for f in files:
        wanted |= set(TECH.get(pathlib.Path(f).suffix, []))
    keep = []
    for part in re.split(r"(?m)^(?=#{2,3} )", text):
        head = part.splitlines()[0] if part else ""
        number = re.match(r"### (\d+)\.", head)
        if head in ("## Ground rules", "## What not to flag", "### Scope discipline") or (number and int(number[1]) in wanted):
            keep.append(part)
    return "".join(keep)


def request_for(case, clone, base):
    kind = case["request"]
    if kind.startswith("run:"):
        return (PROMPTS / kind[4:] / "prompt.md").read_text()
    log = git(clone, "log", "--reverse", "--format=%s%n%n%b%x00", f"{base}..{case['head']}").split("\0")
    messages = [re.sub(r"(?m)^Co-Authored-By:.*$", "", m).strip() for m in log if m.strip()]
    return "The author describes the change like this:\n\n" + "\n\n---\n\n".join(messages[:1] if kind == "first-commit" else messages) + "\n"


def prepare(*ids):
    for name, source in REPOS.items():
        clone = WORK / f"{name}.git"
        if not clone.exists():
            git(source, "clone", "-q", "--bare", "--shared", str(source), str(clone))
    for case in (CASES[i] for i in ids or CASES):
        clone, out = WORK / f"{case['repo']}.git", WORK / "cases" / case["id"]
        base = case["base"] if case["base"] != "merge-base" else git(clone, "merge-base", case["head"], "main").strip()
        if out.exists():
            shutil.rmtree(out)
        (out / "pack").mkdir(parents=True)
        git(clone, "worktree", "prune")
        git(clone, "worktree", "add", "-q", "--detach", str(out / "tree"), case["head"])
        pack = out / "pack"
        diff = git(clone, "diff", base, case["head"])
        files = git(clone, "diff", "--name-only", base, case["head"]).split()
        (pack / "diff.patch").write_text(diff)
        (pack / "changed-files.txt").write_text(git(clone, "diff", "--stat=200", base, case["head"]))
        (pack / "request.md").write_text(request_for(case, clone, base))
        (pack / "rules.md").write_text(rules_for(clone, base, files))
        code = git(clone, "diff", base, case["head"], "--", "*.cs", "*.ts", "*.tsx", ":!*[Tt]ests/*", ":!*.spec.ts")
        added = "\n".join(l[1:] for l in code.splitlines() if l.startswith("+") and not l.startswith("+++"))
        fired = [t for t, pattern in TRIGGERS.items() if re.search(pattern, added)]
        if fired:
            (pack / "checklists.md").write_text("\n\n".join((CHARTERS / f"{t}.md").read_text() for t in fired))
        lines = sum(1 for l in diff.splitlines() if re.match(r"[+-](?![+-]{2} )", l))
        print(f"{case['id']}: {lines} lines, checklists {fired or 'none'}, rules {(pack / 'rules.md').stat().st_size} bytes")


def events(path):
    for line in path.read_text(errors="replace").splitlines():
        try:
            yield json.loads(line)
        except ValueError:
            pass


def cost(path):
    units = [(e.get("data") or {}).get("totalNanoAiu") for e in events(path) if e.get("type") == "session.usage_checkpoint"]
    return max((u for u in units if u), default=0) / 1e9


def spent():
    return sum(cost(p) for p in (WORK / "runs").glob("*/*.jsonl"))


def reserve_budget(name):
    """Refuse a launch that could pass the budget, counting launches still running."""
    (WORK / "runs").mkdir(parents=True, exist_ok=True)
    with open(WORK / "runs/.lock", "w") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        running = list((WORK / "runs").glob("*.running"))
        if spent() + RESERVE * (len(running) + 1) > BUDGET:
            sys.exit(f"budget: {spent():.1f} spent, {len(running)} running, limit {BUDGET:.0f}; not started")
        marker = WORK / "runs" / f"{name}.running"
        marker.touch()
    return marker


def launch(out, step, prompt, tree, pack, agent):
    home = WORK / "home"
    (home / "agents").mkdir(parents=True, exist_ok=True)
    front = "---\nname: kw-reviewer\ndescription: Reviews one finished code change.\n---\n\n"
    (home / "agents/kw-reviewer.agent.md").write_text(front + (HERE / "kw-reviewer.md").read_text())
    log = out / f"{step}.jsonl"
    marker = reserve_budget(f"{out.name}-{step}")
    command = ["copilot", "-p", prompt, *(["--agent", "kw-reviewer"] if agent else []), "--model", MODEL,
               "--available-tools", "view", "rg", "glob", "--allow-all-tools", "--add-dir", str(pack), "--no-ask-user",
               "--disable-builtin-mcps", "--disable-mcp-server", "kw-docs", "--disable-mcp-server", "codegraph",
               "--output-format", "json"]
    start = time.time()
    try:
        with open(log, "w") as stdout, open(out / f"{step}.err", "w") as stderr:
            code = subprocess.run(command, cwd=tree, env={**os.environ, "COPILOT_HOME": str(home)},
                                  stdin=subprocess.DEVNULL, stdout=stdout, stderr=stderr, timeout=1200).returncode
    finally:
        marker.unlink()
    replies = [e["data"]["content"] for e in events(log) if e.get("type") == "assistant.message" and (e.get("data") or {}).get("content")]
    reply = replies[-1] if replies else ""
    (out / f"{step}.md").write_text(reply)
    print(f"{out.name} {step}: exit {code}, {cost(log):.1f} units, {time.time() - start:.0f}s, {len(reply)} chars", flush=True)
    return reply


def run(kind, case_id, number="1"):
    case_dir, out = WORK / "cases" / case_id, WORK / "runs" / f"{kind}-{case_id}-{number}"
    out.mkdir(parents=True)
    tree, pack = case_dir / "tree", out / "pack"
    shutil.copytree(case_dir / "pack", pack)
    if kind == "plain":
        launch(out, "review", (HERE / "plain.md").read_text().format(PACK=pack, TREE=tree), tree, pack, agent=False)
        return
    reply = launch(out, "review", f"MODE: review\nTREE: {tree}\nPACK: {pack}", tree, pack, agent=True)
    if re.search(r"severity:\s*(critical|major)", reply):
        (pack / "findings.md").write_text(reply)
        launch(out, "verify", f"MODE: verify\nTREE: {tree}\nPACK: {pack}\nCheck only the critical and major findings.", tree, pack, agent=True)


def report():
    totals = {}
    for out in sorted(p for p in (WORK / "runs").iterdir() if p.is_dir()):
        steps = [log.stem for log in out.glob("*.jsonl")]
        replies = {step: (out / f"{step}.md").read_text() if (out / f"{step}.md").exists() else "" for step in steps}
        needs_verify = out.name.startswith("v2") and re.search(r"severity:\s*(critical|major)", replies.get("review", ""))
        if not replies.get("review") or (needs_verify and not replies.get("verify")):
            print(out.name, "INCOMPLETE, left out of the median")
            continue
        parts = {log.stem: round(cost(log), 1) for log in sorted(out.glob("*.jsonl"))}
        totals.setdefault(out.name.split("-")[0], []).append(sum(parts.values()))
        print(out.name, parts)
    for kind, values in totals.items():
        print(f"{kind}: {len(values)} runs, median {statistics.median(values):.1f}, total {sum(values):.1f}")


if __name__ == "__main__":
    {"prepare": prepare, "run": run, "report": report}[sys.argv[1]](*sys.argv[2:])
