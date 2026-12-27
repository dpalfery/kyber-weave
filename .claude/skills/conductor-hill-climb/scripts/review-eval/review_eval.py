#!/usr/bin/env python3
"""Compare the draft cheap reviewer with a plain review prompt on past changes with known bugs.

Usage: review_eval.py prepare [case-id ...]
       review_eval.py run <v2|plain|strong|listcheck> <case-id> [run-number]
       review_eval.py report

Set KW_REVIEW_EVAL to the work folder. Repositories come from HC_KW_REPO and HC_DEMO_REPO, saved
demo prompts from HC_COMPARE_RUNS. All reviewers get the same tools and starting commit, and none
has a shell, so later commits stay out of reach. "strong" is the plain prompt on STRONG_MODEL;
"listcheck" lists what must hold for every changed block, then checks each entry in fresh context.
"""
import concurrent.futures, fcntl, json, math, os, pathlib, re, shutil, statistics, subprocess, sys, time

HERE = pathlib.Path(__file__).resolve().parent
WORK = pathlib.Path(os.environ["KW_REVIEW_EVAL"]).resolve()
REPOS = {"kw": pathlib.Path(os.environ.get("HC_KW_REPO", HERE.parents[4])),
         "demo": pathlib.Path(os.environ.get("HC_DEMO_REPO", pathlib.Path.home() / "git/personal/factory/hotshot-logistics-demo"))}
PROMPTS = pathlib.Path(os.environ.get("HC_COMPARE_RUNS", pathlib.Path.home() / "git/personal/claude/hill-climb-compare/runs"))
MODEL = os.environ.get("HC_TEST_MODEL", "gpt-6.1-terra")
STRONG_MODEL = os.environ.get("KW_REVIEW_STRONG_MODEL", "claude-sonnet-5.6")
BUDGET = float(os.environ.get("KW_REVIEW_BUDGET", "250"))
RESERVE = float(os.environ.get("KW_REVIEW_RESERVE", "50"))  # held back for each launch still running; one has cost 49.7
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


def launch(out, step, prompt, tree, pack, agent, model=MODEL):
    home = WORK / "home"
    (home / "agents").mkdir(parents=True, exist_ok=True)
    front = "---\nname: kw-reviewer\ndescription: Reviews one finished code change.\n---\n\n"
    (home / "agents/kw-reviewer.agent.md").write_text(front + (HERE / "kw-reviewer.md").read_text())
    log = out / f"{step}.jsonl"
    marker = reserve_budget(f"{out.name}-{step}")
    command = ["copilot", "-p", prompt, *(["--agent", "kw-reviewer"] if agent else []), "--model", model,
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


BLOCK_LINES = 40  # changed lines in one block
MAX_BATCHES = 3
MIN_BATCH = 30
NOT_LISTED = r"(^|/)[^/]*[Tt]ests?/|\.spec\.ts$|\.(md|json|lock)$"


def blocks_of(diff):
    """Changed code in order, cut into blocks of about BLOCK_LINES changed lines, each within one file."""
    blocks = []
    for part in re.split(r"(?m)^(?=diff --git )", diff):
        name = re.search(r"(?m)^\+\+\+ b/(.+)$", part) or re.search(r"(?m)^--- a/(.+)$", part)
        if not name or re.search(NOT_LISTED, name[1]):
            continue
        text, changed, start, line = [], 0, None, 0
        for row in part.splitlines():
            hunk = re.match(r"@@ -\S+ \+(\d+)", row)
            if hunk:
                line = int(hunk[1])
            elif not line:
                continue  # file header
            elif text and changed >= BLOCK_LINES and not row.startswith(("+", "-")) or changed >= 2 * BLOCK_LINES:
                blocks.append((name[1], start, text))
                text, changed, start = [], 0, None
            if start is None:
                start = line
            text.append(row if hunk else f"{line:5} {row}")
            changed += row.startswith(("+", "-"))
            line += not hunk and not row.startswith("-")
        if changed:
            blocks.append((name[1], start, text))
    return blocks


def listcheck(out, tree, pack):
    blocks = blocks_of((pack / "diff.patch").read_text())
    ids = [f"B{n:02}" for n in range(1, len(blocks) + 1)]
    (pack / "blocks.md").write_text("\n\n".join(f"## {i} {name}:{start}\n" + "\n".join(text) for i, (name, start, text) in zip(ids, blocks)))
    prompt = (HERE / "list.md").read_text().format(PACK=pack, TREE=tree)
    entries = re.findall(r"(?m)^\W*(B\d+ \|.+)$", launch(out, "list", prompt, tree, pack, agent=False))
    missing = sorted(set(ids) - {e.split(" ")[0] for e in entries})
    if missing:
        print(f"{out.name}: no checks for {missing}, asking again", flush=True)
        entries += re.findall(r"(?m)^\W*(B\d+ \|.+)$", launch(out, "list2", f"{prompt}\nThis time write checks only for: {', '.join(missing)}.", tree, pack, agent=False))
        missing = sorted(set(ids) - {e.split(" ")[0] for e in entries})
    entries.sort(key=lambda e: e.split(" ")[0])  # stable: keeps blocks of one file together
    checks = [f"C{n:03} | {e}" for n, e in enumerate(entries, 1)]
    count = min(MAX_BATCHES, math.ceil(len(checks) / MIN_BATCH))
    size = math.ceil(len(checks) / count)

    def check(n):
        batch = checks[n * size:(n + 1) * size]
        (pack / f"checks-{n + 1}.md").write_text("\n".join(batch) + "\n")
        reply = launch(out, f"check{n + 1}", (HERE / "check.md").read_text().format(PACK=pack, TREE=tree, CHECKS=f"checks-{n + 1}.md"), tree, pack, agent=False)
        answered = set(re.findall(r"(?m)^\W*(C\d+) \| \W*(?:holds|BROKEN)", reply))
        return reply.split("FINDINGS", 1)[-1] if "FINDINGS" in reply else "", [c[:4] for c in batch if c[:4] not in answered]

    with concurrent.futures.ThreadPoolExecutor(count) as pool:
        results = list(pool.map(check, range(count)))
    (out / "review.md").write_text("\n".join(findings.strip() for findings, _ in results))
    unanswered = [c for _, left in results for c in left]
    print(f"{out.name}: {len(blocks)} blocks, {len(checks)} checks, blocks unlisted {missing or 'none'}, checks unanswered {unanswered or 'none'}")


def run(kind, case_id, number="1"):
    case_dir, out = WORK / "cases" / case_id, WORK / "runs" / f"{kind}-{case_id}-{number}"
    out.mkdir(parents=True)
    tree, pack = case_dir / "tree", out / "pack"
    shutil.copytree(case_dir / "pack", pack)
    if kind in ("plain", "strong"):
        model = STRONG_MODEL if kind == "strong" else MODEL
        launch(out, "review", (HERE / "plain.md").read_text().format(PACK=pack, TREE=tree), tree, pack, agent=False, model=model)
        return
    if kind == "listcheck":
        listcheck(out, tree, pack)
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
        if out.name.startswith("listcheck"):
            replies["review"] = (out / "review.md").read_text() if (out / "review.md").exists() else ""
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
