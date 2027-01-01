#!/usr/bin/env python3
"""Compare the draft cheap reviewer with a plain review prompt on past changes with known bugs.

Usage: review_eval.py prepare [case-id ...]
       review_eval.py run <v2|plain|strong|listed|replay|remerge|joined|single|loop|skeptic|code|tests|docs|walk|flow|team|settle|second|verify> <case-id> [run-number]
       review_eval.py report

Set KW_REVIEW_EVAL to the work folder. Repositories come from HC_KW_REPO and HC_DEMO_REPO, saved
demo prompts from HC_COMPARE_RUNS, another set of cases from KW_REVIEW_CASES. The free checks of a
case are read from scans/<case-id>.json, written by front.py. All reviewers get the same tools and starting commit, and none
has a shell, so later commits stay out of reach. "strong" is the plain prompt on STRONG_MODEL;
"listed" lists what must hold for every changed block, checks each entry in fresh context and has a
second agent try to refute what is broken. "replay" repeats only the checking on a saved list, "remerge" only the last step.
"joined" joins the findings of plain runs 1 to 3.
"single" gives all the checks of listed run 1 to one agent; the later steps are the same.
"loop" hands the same checks to one continuing session, a few at a time; the later steps are the same.
"skeptic" is the kw-code-skeptic skill as one agent, with the plan and the docs tools; "second" has a second agent, with the docs tool, try to drop its findings.
"code", "tests" and "docs" are the skeptic told to review only that part (pass-<part>.md).
"walk" gives one changed file at a time to sessions that stay open (walk.md and walk-<part>.md), then looks at where the changes meet.
"flow" gives the short text in flow.md to four tracks side by side: code, tests, documents and plan (flow-tracks.md), with the docs and code graph tools.
"team" is the new version of the skeptic: the same four tracks with the kw-skeptic-reviewer agent and its skills, then the kw-skeptic-settler agent on what they found.
"settle" runs only that last agent, on the saved findings of a flow run (or of the kind in KW_REVIEW_SECOND_OF).
KW_REVIEW_EFFORT sets the model's thinking effort and KW_REVIEW_CAP the most units one launch may use.
"""
import concurrent.futures, fcntl, functools, json, math, os, pathlib, re, shutil, statistics, subprocess, sys, threading, time, uuid

import front

HERE = pathlib.Path(__file__).resolve().parent
WORK = pathlib.Path(os.environ["KW_REVIEW_EVAL"]).resolve()
REPOS = {"kw": pathlib.Path(os.environ.get("HC_KW_REPO", HERE.parents[4])),
         "demo": pathlib.Path(os.environ.get("HC_DEMO_REPO", pathlib.Path.home() / "git/personal/factory/hotshot-logistics-demo"))}
PROMPTS = pathlib.Path(os.environ.get("HC_COMPARE_RUNS", pathlib.Path.home() / "git/personal/claude/hill-climb-compare/runs"))
MODEL = os.environ.get("HC_TEST_MODEL", "gpt-6.1-terra")
STRONG_MODEL = os.environ.get("KW_REVIEW_STRONG_MODEL", "claude-sonnet-5.6")
BUDGET = float(os.environ.get("KW_REVIEW_BUDGET", "inf"))
RESERVE = float(os.environ.get("KW_REVIEW_RESERVE", "50"))  # held back for each launch still running; one has cost 49.7
SKILL = pathlib.Path(os.environ.get("KW_REVIEW_SKILL", HERE.parents[2] / "kw-code-skeptic/SKILL.md"))  # another version of the skeptic, to compare
CLAUDE = HERE.parents[3]  # the folder with the agents and the skills
CASE_FILE = pathlib.Path(os.environ.get("KW_REVIEW_CASES", HERE / "cases.json"))
PASSES = ("code", "tests", "docs")  # the skeptic on one part of the change
KINDS = ("v2", "plain", "strong", "listed", "replay", "remerge", "joined", "single", "loop", "skeptic", *PASSES, "walk", "flow", "team", "settle", "second", "verify")
EFFORT = os.environ.get("KW_REVIEW_EFFORT")  # unset is the model's own default
CAP = os.environ.get("KW_REVIEW_CAP")  # units
CHARTERS = HERE.parents[4] / "products/kyber-squad/skills/code-review/references/lenses"

# Checklist triggers: patterns looked for in added lines of code files.
TRIGGERS = {
    "security": r"Process\.Start|ProcessStartInfo|ResolveLinkTarget|LinkTarget|ResolveLinks|Path\.Combine\(|innerHTML",
    "authz-tenancy": r"\[Authorize|\[AllowAnonymous|\[Http(Get|Post|Put|Delete|Patch)",
    "performance": r"\bSELECT\b|(?i:\bselect\s[^;]*?\bfrom\b|\bdelete\s+from\b|\binsert\s+(or\s+\w+\s+)?into\b)",
    "blast-radius-revertibility": r"(?i:\bcreate\s+table\b|\balter\s+table\b)|SchemaVersion",
}


def git(repo, *args):
    return subprocess.run(["git", "-C", str(repo), *args], check=True, capture_output=True, text=True, errors="replace").stdout


def rules_for(clone, base):
    """The whole REVIEW.md, as a real review reads it. Until 2026-12-31 only some sections were given."""
    try:
        return git(clone, "show", f"{base}:REVIEW.md")
    except subprocess.CalledProcessError:
        return "This repository has no REVIEW.md. Follow its AGENTS.md.\n"


def load_cases():
    """The cases by id. An id and a repository name become folders under the work folder, so neither may name a path."""
    try:
        listed = json.loads(CASE_FILE.read_text())["cases"]
        cases = {}
        for case in listed:
            if not all(isinstance(case[key], str) for key in ("id", "repo", "base", "head", "request")):
                raise ValueError(f"a value that is not text in {case}")
            if not re.fullmatch(r"\w[\w.-]*", case["id"]) or case["repo"] not in REPOS or case["id"] in cases:
                raise ValueError(f"a repeated id, or an id or repository that cannot be used: {case['id']!r}, {case['repo']!r}")
            cases[case["id"]] = case
    except (OSError, ValueError, KeyError, TypeError) as error:
        sys.exit(f"{CASE_FILE}: {type(error).__name__}: {error}")
    return cases


def base_of(case):
    return case["base"] if case["base"] != "merge-base" else git(WORK / f"{case['repo']}.git", "merge-base", case["head"], "main").strip()


def request_for(case, clone, base):
    kind = case["request"]
    if kind.startswith("run:"):
        return (PROMPTS / kind[4:] / "prompt.md").read_text()
    log = git(clone, "log", "--reverse", "--format=%s%n%n%b%x00", f"{base}..{case['head']}").split("\0")
    messages = [re.sub(r"(?m)^Co-Authored-By:.*$", "", m).strip() for m in log if m.strip()]
    return "The author describes the change like this:\n\n" + "\n\n---\n\n".join(messages[:1] if kind == "first-commit" else messages) + "\n"


def prepare(*ids):
    cases = load_cases()
    if unknown := [i for i in ids if i not in cases]:
        sys.exit(f"no case {', '.join(unknown)} in {CASE_FILE}")
    chosen = [cases[i] for i in ids or cases]
    for name in sorted({case["repo"] for case in chosen}):  # a repository no chosen case uses may not be there
        clone, source = WORK / f"{name}.git", REPOS[name]
        if not clone.exists():
            git(source, "clone", "-q", "--bare", "--shared", str(source), str(clone))
    for case in chosen:
        clone, out = WORK / f"{case['repo']}.git", WORK / "cases" / case["id"]
        base = base_of(case)
        if out.exists():
            shutil.rmtree(out)
        (out / "pack").mkdir(parents=True)
        git(clone, "worktree", "prune")
        git(clone, "worktree", "add", "-q", "--detach", str(out / "tree"), case["head"])
        pack = out / "pack"
        diff = git(clone, "diff", base, case["head"])
        (pack / "diff.patch").write_text(diff)
        (pack / "changed-files.txt").write_text(git(clone, "diff", "--stat=200", base, case["head"]))
        (pack / "request.md").write_text(request_for(case, clone, base))
        (pack / "rules.md").write_text(rules_for(clone, base))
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
            event = json.loads(line)
        except ValueError:
            continue
        if isinstance(event, dict):
            yield event


def data_of(event):
    data = event.get("data")
    return data if isinstance(data, dict) else {}


def cost(path):
    """The units a log reports, or None when it holds no usage figure: absent is not zero."""
    units = [data_of(e).get("totalNanoAiu") for e in events(path) if e.get("type") == "session.usage_checkpoint"]
    units = [u for u in units if type(u) in (int, float) and math.isfinite(u) and u >= 0]  # JSON also allows true, NaN and -1
    return max(units) / 1e9 if units else None


def spent():
    """Units used so far. A stopped log with output but no usage figure is charged the reserve, never nothing."""
    running = {p.stem for p in (WORK / "runs").glob("*.running")}  # those are reserved for separately
    total = 0.0
    for log in (WORK / "runs").glob("*/*.jsonl"):
        used = cost(log)
        if used is not None:
            total += used
        elif log.stat().st_size and f"{log.parent.name}-{log.stem}" not in running:
            total += RESERVE
    return total


def reserve_budget(name):
    """Refuse a launch that could pass the budget, counting launches still running."""
    (WORK / "runs").mkdir(parents=True, exist_ok=True)
    with open(WORK / "runs/.lock", "w") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        running = list((WORK / "runs").glob("*.running"))
        used = spent()
        if used + RESERVE * (len(running) + 1) > BUDGET:
            sys.exit(f"budget: {used:.1f} spent, {len(running)} running, limit {BUDGET}; not started")
        marker = WORK / "runs" / f"{name}.running"
        marker.touch()
    return marker


def launch(out, step, prompt, tree, pack, agent, model=MODEL, session=None, docs=False):
    """Run one agent to its last reply. With a session id, each call is the next turn of that session, in one log.
    docs gives it the docs tools: True for all of them, or a list of names."""
    docs = DOCS_TOOLS if docs is True else docs or []
    home = WORK / "home"
    (home / "agents").mkdir(parents=True, exist_ok=True)
    front = "---\nname: kw-reviewer\ndescription: Reviews one finished code change.\n---\n\n"
    (home / "agents/kw-reviewer.agent.md").write_text(front + (HERE / "kw-reviewer.md").read_text())
    log = out / f"{step}.jsonl"
    marker = reserve_budget(f"{out.name}-{step}")
    command = ["copilot", "-p", prompt, *(["--agent", "kw-reviewer"] if agent else []), "--model", model,
               *(["--reasoning-effort", EFFORT] if EFFORT else []), *(["--max-ai-credits", CAP] if CAP else []),
               "--available-tools", "view", "rg", "glob", *[f"docs-{tool}" for tool in docs], "--allow-all-tools", "--add-dir", str(pack), "--no-ask-user",
               "--disable-builtin-mcps", "--disable-mcp-server", "kw-docs", "--disable-mcp-server", "codegraph",
               "--output-format", "json", *(["--additional-mcp-config", json.dumps({"mcpServers": {"docs": {"type": "local", "command": shutil.which("kyber-weave-mcp"), "args": ["--repo-root", str(tree)], "tools": docs}}})] if docs else []),
               *([f"--resume={session}" if log.exists() else f"--session-id={session}"] if session else [])]
    before = len(list(events(log))) if log.exists() else 0
    start = time.time()
    code = None
    try:
        with open(log, "a") as stdout, open(out / f"{step}.err", "a") as stderr:
            code = subprocess.run(command, cwd=tree, env={**os.environ, "COPILOT_HOME": str(home)},
                                  stdin=subprocess.DEVNULL, stdout=stdout, stderr=stderr, timeout=3600).returncode
    finally:
        marker.unlink()
        if code != 0:  # kept on disk so that report never counts this run, whatever an earlier turn saved
            (out / f"{step}.failed").write_text("copilot did not finish\n" if code is None else f"copilot exit {code}\n")
    if code != 0:
        sys.exit(f"{out.name} {step}: copilot exit {code}; its reply is not used, see {out / f'{step}.err'}")
    replies = [e["data"]["content"] for e in list(events(log))[before:] if e.get("type") == "assistant.message" and isinstance(data_of(e).get("content"), str) and data_of(e)["content"]]
    reply = replies[-1] if replies else ""
    with open(out / f"{step}.md", "a") as text:
        text.write(reply + "\n")
    used = cost(log)
    print(f"{out.name} {step}: exit {code}, {'unknown' if used is None else f'{used:.1f}'} units, {time.time() - start:.0f}s, {len(reply)} chars", flush=True)
    return reply


DOCS_TOOLS = ["docs_answer_question_from_repo_documentation", "docs_get_coding_standard_for_technology"]
BLOCK_LINES = 40  # changed lines in one block
SEVERITIES = ("Critical", "Major", "Minor")
CHECK_BATCH = int(os.environ.get("KW_REVIEW_CHECK_BATCH", "12"))  # checks or reports for one agent
LOOP_STEP = int(os.environ.get("KW_REVIEW_LOOP_STEP", "5"))  # checks handed out in one turn of a looped session
LOOP_TOKENS = 150_000  # a session longer than this is replaced; above 272,000 every token costs double
PARALLEL = 5  # agents running at once for one change
LIST_MODEL = os.environ.get("KW_REVIEW_LIST_MODEL", MODEL)
CHECK_MODEL = os.environ.get("KW_REVIEW_CHECK_MODEL", MODEL)
CONFIRM_MODEL = os.environ.get("KW_REVIEW_CONFIRM_MODEL", MODEL)
NOT_LISTED = r"(^|/)[^/]*[Tt]ests?/|\.spec\.ts$|\.(md|json|lock)$"


def blocks_of(diff):
    """Changed code in order, cut into blocks of about BLOCK_LINES changed lines, each within one file."""
    blocks = []
    for part in re.split(r"(?m)^(?=diff --git )", diff):
        head = part.split("\n@@", 1)[0].splitlines()
        named = {row[:4]: front.header_path(row) for row in head if row.startswith(("--- ", "+++ "))}
        name = named.get("+++ ") or named.get("--- ")  # a deleted file is named by the old header only
        if not name or re.search(NOT_LISTED, name):
            continue
        text, changed, start, line = [], 0, None, None  # a deleted file's hunk starts at line 0
        for row in part.splitlines():
            hunk = re.match(r"@@ -\S+ \+(\d+)", row)
            if hunk:
                line = int(hunk[1])
            elif line is None:
                continue  # file header
            elif text and changed >= BLOCK_LINES and not row.startswith(("+", "-")) or changed >= 2 * BLOCK_LINES:
                blocks.append((name, start, text))
                text, changed, start = [], 0, None
            if start is None:
                start = line
            text.append(row if hunk else f"{line:5} {row}")
            changed += row.startswith(("+", "-"))
            line += not hunk and not row.startswith(("-", "\\"))
        if changed:
            blocks.append((name, start, text))
    return blocks


def in_batches(out, step, items, prompt, model, size=CHECK_BATCH):
    """Give each batch of numbered lines to its own fresh agent and return the replies joined."""
    tree, pack = prompt.keywords["TREE"], prompt.keywords["PACK"]

    def one(n):
        name = f"{step}-{n // size + 1}.md"
        (pack / name).write_text("\n".join(items[n:n + size]) + "\n")
        return launch(out, name[:-3], prompt(name), tree, pack, agent=False, model=model)

    with concurrent.futures.ThreadPoolExecutor(PARALLEL) as pool:
        return "\n".join(pool.map(one, range(0, len(items), size)))


def session_tokens(session):
    """Tokens a session holds after its last turn, and whether Copilot shortened its history."""
    seen = list(events(WORK / "home/session-state" / session / "events.jsonl"))
    held = [data_of(e).get("currentTokens") or 0 for e in seen if e.get("type") == "session.shutdown"]
    return held[-1] if held else 0, any("compaction" in str(e.get("type", "")) for e in seen)


def in_loop(out, tree, pack, checks):
    """Hand a few checks at a time to one session. It sees the next ones only when these are answered with real code."""
    replies, session, part, step = [], None, 0, ""
    for n in range(0, len(checks), LOOP_STEP):
        now = checks[n:n + LOOP_STEP]
        if session is None:
            session, part = str(uuid.uuid4()), part + 1
            step = f"check-{part}"
            (pack / f"{step}.md").write_text("\n".join(now) + "\n")
            prompt = (HERE / "check.md").read_text().format(PACK=pack, TREE=tree, CHECKS=f"{step}.md")
        else:
            prompt = "The next checks. Same rules, same answer format. Open the code each one needs; do not answer from memory of an earlier check.\n\n" + "\n".join(now)
        reply = launch(out, step, prompt, tree, pack, agent=False, model=CHECK_MODEL, session=session)
        settled = {a[0] for a in answers(tree, reply) if a[1] == "broken" or a[5]}
        again = [c for c in now if c.split(" ")[0] not in settled]
        if again:
            ask = "These have no answer, or the code you quoted is not in the file you named. Answer them again, with code copied exactly from one place.\n\n"
            second = launch(out, step, ask + "\n".join(again), tree, pack, agent=False, model=CHECK_MODEL, session=session)
            redo = {a[0] for a in answers(tree, second)}
            reply = "\n".join(l for l in reply.splitlines() if not (m := re.match(r"\W*(C\d+) ", l)) or padded(m[1]) not in redo) + "\n" + second
        replies.append(reply)
        held, shortened = session_tokens(session)
        print(f"{out.name} {step}: {n + len(now)} of {len(checks)} checks, {len(again)} asked again, session holds {held} tokens{', history was shortened' if shortened else ''}", flush=True)
        if held > LOOP_TOKENS or shortened:
            session = None
    return "\n".join(replies)


def padded(token):
    """An id as it was handed out: "B1" is B01 and "C7" is C007."""
    return re.sub(r"^([BCF])0*(\d+)", lambda m: f"{m[1]}{int(m[2]):0{2 if m[1] == 'B' else 3}}", token)


def quoted(tree, place, code):
    """True when the quoted code really is in the file it names, whatever its spacing."""
    path = (tree / re.sub(r":[\d,\s-]*$", "", place.strip("` "))).resolve()
    squeeze = lambda text: re.sub(r"\s+", "", text)
    wanted = squeeze(code.strip(" `"))
    return bool(wanted) and path.is_relative_to(tree.resolve()) and path.is_file() and wanted in squeeze(path.read_text(errors="replace"))


def answers(tree, reply):
    """Every answer line as (number, verdict, place, code, reason); code may itself hold a bar."""
    for row in re.findall(r"(?m)^\W*(C\d+ \| .+)$", reply):
        number, verdict, place, rest = ([*map(str.strip, row.split(" | ", 3))] + [""] * 4)[:4]
        code, reason = m.groups() if (m := re.match(r"(`+.*`+) \| (.*)", rest)) else (rest, "")
        verdict = verdict.strip("*` ").lower()
        if verdict in ("holds", "broken"):
            yield padded(number), verdict, place.strip("` "), code, reason, quoted(tree, place, code)


def checking(out, tree, pack, checks, size=CHECK_BATCH, loop=False):
    """Answer every check, then have a fresh agent try to refute what is reported broken."""
    ask = functools.partial(lambda name, PACK, TREE: (HERE / "check.md").read_text().format(PACK=PACK, TREE=TREE, CHECKS=name), PACK=pack, TREE=tree)
    found = list(answers(tree, in_loop(out, tree, pack, checks) if loop else in_batches(out, "check", checks, ask, CHECK_MODEL, size)))
    settled = {a[0] for a in found if a[1] == "broken" or a[5]}
    again = [c for c in checks if c.split(" ")[0] not in settled]
    if again and not loop:  # no answer, or "holds" without code that exists
        second = list(answers(tree, in_batches(out, "recheck", again, ask, CHECK_MODEL, size)))
        found = [a for a in found if a[0] in settled] + second
    left = sorted({c.split(" ")[0] for c in checks} - {a[0] for a in found if a[1] == "broken" or a[5]})
    if left:  # the findings are still merged, to be read; the run is not one to count
        (out / "unanswered.failed").write_text(" ".join(left) + "\n")
    broken = [a for a in found if a[1] == "broken"]
    reports = {f"F{n:03}": a for n, a in enumerate(broken, 1)}
    (out / "answers.json").write_text(json.dumps(found, indent=1))
    lines = []
    if reports:
        ask = functools.partial(lambda name, PACK, TREE: (HERE / "confirm.md").read_text().format(PACK=PACK, TREE=TREE, REPORTS=name), PACK=pack, TREE=tree)
        # Reports on one file go to one agent, so that it can see which are the same problem.
        ordered = sorted(reports.items(), key=lambda r: r[1][2])
        reply = in_batches(out, "confirm", [f"{f} | {a[2]} | {a[3]} | {a[4]}" for f, a in ordered], ask, CONFIRM_MODEL)
        verdicts = {padded(m[1]): m[2] for m in re.finditer(r"(?m)^\W*(F\d+) \| (.+)$", reply)}
        for number, a in ordered:
            verdict = verdicts.get(number, "")
            real = re.match(r"\W*real\W*\| \W*(\w+)\W*\| (\S+) \| (.+)", verdict, re.I)
            if real and real[1].capitalize() in SEVERITIES:
                lines.append(f"- **{real[1].capitalize()} — `{real[2].strip('`')}`** ({number}, {a[0]}): {real[3]}")
            elif not verdict or not re.match(r"\W*(refuted|same as)", verdict, re.I):
                lines.append(f"- **Major — `{a[2]}`** ({number}, {a[0]}) (not confirmed): {a[4]}")
    print(f"{out.name}: {len(checks)} checks, {len(broken)} reported broken, {len(lines)} left after the second look, unanswered or without real code {left or 'none'}", flush=True)
    merge(out, tree, pack, lines)


MERGED = re.compile(r"(?m)^\W*((?:[FC]\d+[ ,]*)+)\| \W*(\w+)\W*\| ([^|]+?) \| (.+)$")


def merge(out, tree, pack, lines):
    """Join repeated findings. Critical and major ones are the review; the rest go to notes.md."""
    (pack / "confirmed.md").write_text("\n".join(lines) + "\n")
    # A line that was joined before carries several numbers, and any of them names it.
    waiting = {number: line for line in lines for number in re.findall(r"F\d+", re.search(r"\(((?:[FC]\d+[, ]*)+)\)", line)[1])}
    joined = []
    if len(lines) > 1:
        reply = launch(out, "merge", (HERE / "merge.md").read_text().format(PACK=pack), tree, pack, agent=False)
        for numbers, severity, place, text in MERGED.findall(reply):
            if severity.capitalize() not in SEVERITIES:
                print(f"{out.name}: the merge gave {numbers.strip()} the severity {severity!r}; its findings are kept as they were", flush=True)
                continue
            taken = {waiting[n] for n in map(padded, re.findall(r"F\d+", numbers)) if n in waiting}
            mine = [n for n, line in waiting.items() if line in taken]
            for n in mine:
                del waiting[n]
            if mine:
                joined.append(f"- **{severity.capitalize()} — `{place.replace('`', '')}`** ({', '.join(mine)}): {text}")
    kept = list(dict.fromkeys(waiting.values()))
    joined += kept  # a finding the merge forgot is kept as it was
    minor = [line for line in joined if line.startswith("- **Minor")]
    (out / "review.md").write_text("\n".join(line for line in joined if line not in minor) + "\n")
    (out / "notes.md").write_text("\n".join(minor) + "\n")
    print(f"{out.name}: {len(joined) - len(minor)} critical or major findings, {len(minor)} minor notes, {len(kept)} kept unmerged", flush=True)


def scan_of(case_id):
    """What the free checks found for a case."""
    scan = WORK / "scans" / f"{case_id}.json"
    if not scan.exists():
        return {"hits": [], "failed": {"all": "not run"}}
    try:
        found = json.loads(scan.read_text())
        usable = isinstance(found["failed"], dict) and all(
            type(hit["line"]) is int and all(isinstance(hit[key], str) for key in ("tool", "rule", "file", "message")) for hit in found["hits"])
    except (ValueError, KeyError, TypeError, AttributeError):
        usable = False
    if not usable:
        sys.exit(f"{scan}: not a result of the free checks; run front.py again")
    return found


def saved_checks(case_id):
    """The checks listed run 1 of a case handed out, in number order."""
    pack = WORK / f"runs/listed-{case_id}-1/pack"
    saved = sorted(line for path in pack.glob("check-*.md") for line in path.read_text().splitlines() if line.strip())
    if not saved:
        sys.exit(f"{pack}: no saved checks; run listed {case_id} first")
    return saved


def listing(out, tree, pack, case, scan):
    """Build the list: ready-made checks from the script first, then what one agent adds for every block."""
    diff = (pack / "diff.patch").read_text()
    files = list(front.added_lines(diff))
    blocks = blocks_of(diff)
    ids = [f"B{n:02}" for n in range(1, len(blocks) + 1)]
    (pack / "blocks.md").write_text("\n\n".join(f"## {i} {name}:{start}\n" + "\n".join(text) for i, (name, start, text) in zip(ids, blocks)))
    try:
        rules, _ = front.repository_rules(git(WORK / f"{case['repo']}.git", "show", f"{base_of(case)}:REVIEW.md"), files)
    except subprocess.CalledProcessError:
        rules = "This repository has no REVIEW.md. Follow its AGENTS.md.\n"
    (pack / "rules.md").write_text(rules)
    (pack / "questions.md").write_text("\n\n".join(front.questions(tree, files).values()))
    if scan["failed"]:
        print(f"{out.name}: free checks that did not run: {scan['failed']}", flush=True)

    def block_at(name, line):
        """The block that holds a line, else the last one before it in the same file, else the whole change."""
        before = [i for i, (file, start, _) in zip(ids, blocks) if file == name and start <= line]
        return before[-1] if before else "B00"

    ready = [f"{block_at(name, line)} | {name}:{line} | {text} | {where}" for name, line, text, where in front.ready_checks(diff, scan["hits"])]
    (pack / "ready.md").write_text("\n".join(ready) + "\n")
    prompt = (HERE / "list.md").read_text().format(PACK=pack, TREE=tree)
    entries = block_entries(launch(out, "list", prompt, tree, pack, agent=False, model=LIST_MODEL))
    missing = sorted({"B00", *ids} - {e.split(" ")[0] for e in entries})
    if missing:
        print(f"{out.name}: no checks for {missing}, asking again", flush=True)
        entries += block_entries(launch(out, "list2", f"{prompt}\nThis time write checks only for: {', '.join(missing)}.", tree, pack, agent=False, model=LIST_MODEL))
        if unlisted := sorted(set(missing) - {e.split(" ")[0] for e in entries}):
            (out / "unlisted.failed").write_text(" ".join(unlisted) + "\n")
            print(f"{out.name}: still no checks for {unlisted}; this run will not be counted", flush=True)
    print(f"{out.name}: {len(ready)} ready-made checks, {len(entries)} from the list maker, {len(blocks)} blocks", flush=True)
    return ready + entries


def block_entries(reply):
    """The checks a list reply writes, each under the block id as blocks.md has it."""
    return [padded(entry) for entry in re.findall(r"(?m)^\W*(B\d+ \|.+)$", reply)]


def numbered(entries):
    """Number the checks, keeping those on the same block together."""
    return [f"C{n:03} | {e}" for n, e in enumerate(sorted(entries, key=lambda e: e.split(" ")[0]), 1)]


def plan_of(tree, pack):
    """The plans and specs the change itself adds or edits, as one line for the prompt."""
    found = re.findall(r'(?m)^diff --git .*? ("?b/.+\.md"?)$', (pack / "diff.patch").read_text(errors="replace"))
    names = [front.unquote(name)[2:] for name in found]
    plans = [n for n in names if re.search(r"/(plans|specs)/", n) and not n.endswith("README.md") and (tree / n).is_file()]
    return "The plan is " + ", ".join(f"`{tree / n}`" for n in plans) + "." if plans else "No plan was handed over with this change."


WALKERS = threading.Semaphore(int(os.environ.get("KW_REVIEW_WALKERS", "4")))  # sessions of "walk" running at once, over all cases
WALK_TOKENS = 100_000  # a session holding more is replaced, before Copilot shortens its history
ITEM_TOKENS = 50_000  # one file's change is cut between hunks above this, at four characters a token
WHOLE_FILE = 400  # a changed file up to this many lines is handed over whole
WHOLE_CHARS = 40_000  # unless it is longer than this, as an index with a paragraph on each line is
AROUND = 60  # lines handed over around each change in a longer file
AROUND_DOCS = 10  # the same for a document, where one line can be a whole paragraph or table row
SPLIT_CODE = 8  # more changed code files than this go to two sessions
STANDARDS = ["docs_get_coding_standard_for_technology"]
READ_SYMBOL = ["code_read_symbol_source", "code_find_symbol_definition"]
TRACK_TOOLS = {  # the docs server's tools for each track of "flow"; the code_ tools read the CodeGraph index
    "code": [*READ_SYMBOL, "code_list_callers_of_symbol", "code_show_impact_of_changing_symbol"],
    "tests": [*READ_SYMBOL, "code_show_impact_of_changing_symbol"],
    "docs": [*READ_SYMBOL, "docs_answer_question_from_repo_documentation", "docs_find_documents_citing_code_symbol"],
    "plan": [*READ_SYMBOL, "docs_answer_question_from_repo_documentation", "code_list_callers_of_symbol"],
}
SETTLE_TOOLS = [*READ_SYMBOL, "code_list_callers_of_symbol", "docs_answer_question_from_repo_documentation"]
PLAN_FILE = re.compile(r"^docs/(?:archive/)?(?:plans|specs|todo|adr)/(?!README)")
WALK_LINE = re.compile(r"(?m)^\s*[-*] \*\*(critical|major|minor|old (?:critical|major|minor)|not proven|dropped|promise)\*\* — (`[^`]+`.*)$", re.I)
MACRO = {
    "The changed files among themselves": "For each promise, and for each pair of changed files that touch each other: does the other side know? Do two places work out the same path, limit, name, default or rule differently? When one side fails, follow the error to the one that must handle it. In which order do they run, and what if the second runs first, or both at once?",
    "The files outside the change": "For each promise, search the whole code folder for whoever uses it: callers, readers, settings, workflows, help texts and documents that are not in the change. Who still expects the old behaviour? What should have changed too?",
    "What no test proves": "Take each changed branch, limit and failure in the product code. Name the test that would fail if it were wrong, after searching all the tests. If there is none, that is a finding: Major for the main behaviour the request asks for, otherwise Minor.",
    "The request": "Take each thing the request asks for or states. Is it all there, everywhere it applies? What did the change do that nobody asked for?",
}


def part_of(name):
    """Which questions fit a changed file, or None for one that is not reviewed."""
    if re.search(r"\.lock$|(^|/)(package-lock|packages\.lock)\.json$", name):
        return None
    if name.endswith(".md"):
        return "docs"
    return "tests" if re.search(r"Tests?(?![a-z])|(?<![a-z])tests?(?![a-z])|\.spec\.", name) else "code"


def in_place(source, hunks, around=AROUND):
    """The changed lines inside the text around them: numbered, "+" added, "-" removed."""
    added, removed, near = set(), {}, set()
    for hunk in hunks:
        line = int(re.match(r"@@ -\S+ \+(\d+)", hunk)[1])
        first = line
        for row in hunk.splitlines()[1:]:
            if row.startswith("-"):
                removed.setdefault(line, []).append(row[1:])
            elif not row.startswith("\\"):
                if row.startswith("+"):
                    added.add(line)
                line += 1
        near.update(range(first - around, line + around))
    rows, last, whole = [], 0, len(source) <= WHOLE_FILE and sum(map(len, source)) <= WHOLE_CHARS
    for n in range(1, len(source) + 2):
        rows += [f"-      {row}" for row in removed.get(n, [])]
        if n <= len(source) and (whole or n in near):
            if n != last + 1:
                rows.append("...")
            rows.append(f"{'+' if n in added else ' '}{n:5} {source[n - 1]}")
            last = n
    return "\n".join(rows)


def walk_items(diff, tree):
    """One item for each changed file, as (part, title, change). A very large change is cut between hunks."""
    items = []
    for chunk in re.split(r"(?m)^(?=diff --git )", diff):
        head, *hunks = re.split(r"(?m)^(?=@@ )", chunk)
        named = {row[:4]: front.header_path(row) for row in head.splitlines() if row.startswith(("--- ", "+++ "))}
        name = named.get("+++ ") or named.get("--- ")
        part = part_of(name) if name else None
        if not part or not hunks:
            continue
        pieces = [[]]
        for hunk in hunks:
            if pieces[-1] and sum(map(len, pieces[-1])) + len(hunk) > ITEM_TOKENS * 4:
                pieces.append([])
            pieces[-1].append(hunk)
        kept = tree / name if named.get("+++ ") else None
        source = kept.read_text(errors="replace").split("\n") if kept and kept.is_file() else None
        for n, piece in enumerate(pieces, 1):
            title = name + (" (deleted)" if not named.get("+++ ") else "") + (f", part {n} of {len(pieces)}" if len(pieces) > 1 else "")
            items.append((part, title, f"```diff\n{(in_place(source, piece, AROUND_DOCS if part == 'docs' else AROUND) if source else ''.join(piece)).rstrip()}\n```"))
    return items


def halves(items):
    """Two lists of about the same size, with neighbouring files kept together."""
    total, seen, lists = sum(len(text) for _, text in items), 0, ([], [])
    for item in items:
        lists[seen >= total / 2].append(item)
        seen += len(item[1])
    return [part for part in lists if part]


def walk(out, name, tree, pack, intro, items, docs):
    """Hand one item at a time to one session, which reads its instructions once, and return the answer lines."""
    lines, session, part = [], None, 0

    def already():
        """What this walk has reported so far, for a session that did not see it."""
        told = [f"- {body}" for kind, body, _ in lines if kind not in ("promise", "dropped")]
        return "\n# Reported for earlier items: do not report these again\n\n" + "\n".join(told) + "\n" if told else ""

    def ask(text):
        nonlocal session, part
        for attempt in (1, 2):
            opening = session is None
            if opening:
                session, part = str(uuid.uuid4()), part + 1
            try:
                return launch(out, f"{name}-{part}", (intro + already() if opening else "The next item. Same way of working, same answer forms.\n") + text, tree, pack, agent=False, docs=docs, session=session)
            except SystemExit:
                if attempt == 2:
                    raise
                failed, session = out / f"{name}-{part}.failed", None
                failed.unlink(missing_ok=True)  # the item is asked again in a new session
                print(f"{out.name} {name}: a launch failed, the item goes to a new session", flush=True)

    with WALKERS:
        for n, (title, text) in enumerate(items, 1):
            item = f"\n# Item {n} of {len(items)}: {title}\n\n{text}\n"
            reply = ask(item)
            readable = lambda: WALK_LINE.findall(reply) or re.search(r"(?mi)^\W*nothing found\.?\W*$", reply)
            if not readable():
                reply = ask(f"\nYour answer has no line in the agreed forms. Write the whole answer for this item again, in those forms.\n{item}")
                if not readable():
                    (out / f"{name}-item-{n}.failed").write_text(title + "\n")
            lines += [(kind.lower(), body, title) for kind, body in WALK_LINE.findall(reply)]
            held, shortened = session_tokens(session)
            print(f"{out.name} {name}: {n} of {len(items)}, {title}, session holds {held} tokens{', history was shortened' if shortened else ''}", flush=True)
            if held > WALK_TOKENS or shortened:
                session = None
    return lines


def walking(out, tree, pack):
    """Every changed file by itself, then where the changes meet."""
    diff = (pack / "diff.patch").read_text(errors="replace")
    rules = "\n# The rules of this repository that fit this change\n\n" + front.repository_rules((pack / "rules.md").read_text(), list(front.added_lines(diff)))[0]
    base = (HERE / "walk.md").read_text().format(PACK=pack, TREE=tree)
    items, jobs = walk_items(diff, tree), []
    for part in PASSES:
        mine = [(title, text) for kind, title, text in items if kind == part]
        for n, some in enumerate(halves(mine) if part == "code" and len(mine) > SPLIT_CODE else [mine] if mine else [], 1):
            jobs.append((f"{part}{n}", base + (HERE / f"walk-{part}.md").read_text() + rules, some, [] if part == "docs" else STANDARDS))
    with concurrent.futures.ThreadPoolExecutor(len(jobs) or 1) as pool:
        lines = [line for found in pool.map(lambda job: walk(out, job[0], tree, pack, *job[1:]), jobs) for line in found]
    promises = "\n".join(f"- {body}" for kind, body, _ in lines if kind == "promise") or "None."
    told = "\n".join(dict.fromkeys(f"- {body}" for kind, body, _ in lines if kind not in ("promise", "dropped"))) or "None."
    last = (HERE / "walk-macro.md").read_text().format(PROMISES=promises, REPORTED=told)
    lines += walk(out, "macro", tree, pack, base + last + rules, list(MACRO.items()), [])
    (out / "answers.json").write_text(json.dumps(lines, indent=1))
    of = lambda *kinds: list(dict.fromkeys(f"- **{kind.capitalize()}** — {body}" for kind, body, _ in lines if kind in kinds))
    found, old, open_ = of("critical", "major", "minor"), of("old critical", "old major", "old minor"), of("not proven")
    show = lambda rows: "\n".join(rows) or "None"
    (out / "review.md").write_text(f"{show(found) if found else 'No findings.'}\n\n# Old problems\n\n{show(old)}\n\n# Not proven\n\n{show(open_)}\n")
    print(f"{out.name}: {len(items)} files, {len(found)} findings, {len(old)} old, {len(open_)} not proven, {len(of('dropped'))} dropped", flush=True)


def lists_of(items):
    """The items in order, in lists of at most ITEM_TOKENS."""
    lists, size = [], 0
    for item in items:
        if not lists or size + len(item[1]) > ITEM_TOKENS * 4:
            lists.append([])
            size = 0
        lists[-1].append(item)
        size += len(item[1])
    return lists


def plans_of(diff, request, tree):
    """The plans, specs, todos and decision records that the change edits or the request names."""
    names = [path for path in re.findall(r"(?m)^\+\+\+ b/(.+\.md)$", diff) if PLAN_FILE.search(path)]
    names += [path for path in re.findall(r"docs/[\w./-]+\.md", request) if PLAN_FILE.search(path)]
    for number in re.findall(r"\bADR[ -]?(\d+)", request):
        names += [str(path.relative_to(tree)) for path in sorted((tree / "docs/adr").glob(f"{int(number):04}-*.md"))]
    return [name for name in dict.fromkeys(names) if (tree / name).is_file()]


def repeated(diff, tree):
    """What the documentation check says about the changed lines: statements that stand in two places, or may disagree."""
    added = {name: lines for name, lines in front.added_lines(diff).items() if name.endswith(".md")}
    if not any(added.values()):
        return ""
    told = subprocess.run(["kyber-weave", "docs", "integrity-check", str(tree), "--format", "json"], capture_output=True, text=True, check=True, timeout=120)
    rows = []
    for entry in json.loads(told.stdout)["findings"]:
        places = [(place["file"].split(f"{tree}/")[-1], place["startLine"], place.get("endLine") or place["startLine"])
                  for place in (entry, *entry.get("relatedLocations", [])) if place.get("startLine")]
        if any(first <= line <= last for name, first, last in places for line in added.get(name, ())):
            rows.append(f"- {entry['message']} " + ", ".join(f"`{name}:{first}`" for name, first, _ in places))
    return "\n\n## Changed statements that also stand elsewhere: do both places still hold?\n\n" + "\n".join(rows) if rows else ""


def body_of(path):
    """The text of an agent or a skill, without its front matter."""
    return path.read_text().split("---\n", 2)[2].lstrip("\n")


def material(tree, pack, hint=""):
    """Where the change is, and the repository's rules that fit it."""
    files = list(front.added_lines((pack / "diff.patch").read_text(errors="replace")))
    rules = front.repository_rules((pack / "rules.md").read_text(), files)[0]
    return f"\n# Where things are\n\nThe code after the change: `{tree}`. The whole change: `{pack}/diff.patch`. The request: `{pack}/request.md`. In a list, `+` is an added line and `-` a removed one.{hint}\n\n# The rules of this repository that fit this change\n\n{rules}\n\n"


def in_tracks(out, tree, pack, intro, tracks, hint=""):
    """Four tracks side by side: code, tests, documents and plan. Returns (severity, "`place`: text") for each finding."""
    diff, request = (pack / "diff.patch").read_text(errors="replace"), (pack / "request.md").read_text()
    about = material(tree, pack, hint) + "# Your list\n\n"
    items = walk_items(diff, tree)
    changed = "The changed files:\n\n" + "\n".join(f"- `{title}`" for _, title, _ in items)
    plans = "\n".join(f"- `{name}`" for name in plans_of(diff, request, tree)) or "None was found. Use the request."
    jobs = [("plan1", "plan", f"{request}\n## The plans and decision records\n\n{plans}\n\n{changed}")]
    for part in PASSES:
        lists = lists_of([item[1:] for item in items if item[0] == part])
        if part == "docs" and not lists:  # a change without documents can still make one wrong
            lists = [[]]
        for n, some in enumerate(lists, 1):
            jobs.append((f"{part}{n}", part, "\n\n".join(f"## {title}\n\n{change}" for title, change in some) + (f"\n\n{changed}{repeated(diff, tree)}" if part == "docs" and n == 1 else "")))

    def ask(job):
        name, part, mine = job
        with WALKERS:
            return launch(out, name, f"{intro}\n# Your part\n\n{tracks[part]}\n{about}{mine}", tree, pack, agent=False, docs=TRACK_TOOLS[part])

    with concurrent.futures.ThreadPoolExecutor(len(jobs)) as pool:
        found = [(kind.capitalize(), body) for reply in pool.map(ask, jobs) for kind, body in WALK_LINE.findall(reply)]
    print(f"{out.name}: {len(items)} files, {len(found)} findings", flush=True)
    return list(dict.fromkeys(found))


def listed_findings(found):
    return ("\n".join(f"- **{severity}** — {body}" for severity, body in found) or "No findings.") + "\n"


def flow(out, tree, pack):
    """The short text for four tracks side by side."""
    tracks = dict(re.findall(r"(?ms)^## (\w+)\n\n(.+?)(?=\n\n## |\Z)", (HERE / "flow-tracks.md").read_text().strip()))
    hint = " Read one method with `code_read_symbol_source` instead of opening its whole file."
    (out / "review.md").write_text(listed_findings(in_tracks(out, tree, pack, (HERE / "flow.md").read_text(), tracks, hint)))


def team(out, tree, pack):
    """The new version: the reviewer agent with one skill for each track, then the settler agent."""
    tracks = {part: body_of(CLAUDE / f"skills/kw-skeptic-{part}/SKILL.md") for part in TRACK_TOOLS}
    found = in_tracks(out, tree, pack, body_of(CLAUDE / "agents/kw-skeptic-reviewer.md"), tracks)
    (out / "found.md").write_text(listed_findings(found))  # paid for, so kept when the next step fails
    settle(out, tree, pack, found)


SETTLED = re.compile(r"(?mi)^\W*((?:F\d+[ ,]*)+)\|\W*(critical|major|minor|dropped)\W*\| (.+)$")
FOUND_LINE = r"\s*[-*] \*\*(critical|major|minor)\*\* — (`[^`]+`.*)$"


def settle(out, tree, pack, found):
    """One fresh agent joins, disproves and rates. What it leaves out or cannot prove wrong stays as it was reported."""
    severity_of = {}
    for severity, body in found:
        severity_of.setdefault(body, severity)
    reports = {f"F{n:03}": body for n, body in enumerate(sorted(severity_of), 1)}  # by place, without the severity or the track
    if not reports:
        (out / "review.md").write_text("No findings.\n")
        return
    place_of = lambda number: re.match(r"`([^`]+)`", reports[number])[1]
    listed = "\n".join(f"{number} | {body}" for number, body in reports.items())
    reply = launch(out, "settle", f"{body_of(CLAUDE / 'agents/kw-skeptic-settler.md')}{material(tree, pack)}# The reports\n\n{listed}\n", tree, pack, agent=False, docs=SETTLE_TOOLS)
    waiting, kept, dropped = dict(reports), [], []
    for numbers, verdict, rest in SETTLED.findall(reply):
        mine = [n for n in dict.fromkeys(map(padded, re.findall(r"F\d+", numbers))) if n in waiting]
        place, _, text = rest.partition(" | ")
        if not mine or not text.strip():
            continue
        if verdict.lower() == "dropped":
            reason, (place, _, proof) = place.strip("*` ").lower(), text.partition(" | ")
            copied = m[2] if (m := re.match(r"(`+)(.+?)\1", proof.strip())) else proof
            stands = len(re.sub(r"\W", "", copied)) > 5 and any(quoted(root, place, copied) for root in (tree, pack))
            if not (reason == "nobody" and proof.strip() or reason in ("wrong", "handled", "chosen") and stands):
                continue
            dropped += [f"- {n}, {reason}: {reports[n]} — {place.strip('` ')}: {proof.strip()}" for n in mine]
        else:
            place = place.strip("` ")
            others = [f"`{other}`" for other in dict.fromkeys(map(place_of, mine)) if other != place]
            text, _, fix = text.rpartition(" | ") if " | " in text else (text, "", "")
            kept.append((verdict.capitalize(), f"`{place}`: {text}{f' Fix: {fix}' if fix else ''} ({', '.join(mine)}{'; reported at ' + ', '.join(others) if others else ''})"))
        for number in mine:
            del waiting[number]
    joined = len(kept)
    kept += [(severity_of[body], f"{body} ({number}, as reported)") for number, body in waiting.items()]
    kept.sort(key=lambda finding: SEVERITIES.index(finding[0]))
    (pack / "reports.md").write_text(listed + "\n")
    (out / "review.md").write_text(listed_findings(kept) + "\n# Dropped\n\n" + ("\n".join(dropped) or "None") + "\n")
    if len(waiting) == len(reports):
        (out / "settle.failed").write_text("no report was settled\n")
    print(f"{out.name}: {len(reports)} reports, {joined} left after joining, {len(dropped)} dropped, {len(waiting)} as reported", flush=True)


# The one form plain.md and skeptic-task.md ask for: - **Major** — `path/File.cs:12`: what goes wrong
SEVERITY_FIRST = r"\s*(?:[-*]|\d+\.)\s*\W*(critical|major|minor)\b\W*(.+)$"
PLACE_APART = r"\W*(critical|major|minor)\W+`([^`]+)`[\s:*]*(.+)"


def findings_in(source, pattern):
    """The findings of a saved reply. A reply that cannot be read is never taken for one with nothing to report."""
    if not source.is_file():
        sys.exit(f"{source}: no saved reply; make that run first")
    text = source.read_text()  # whole: the report's headings may come in any order
    found = [m.groups() for line in text.splitlines() if (m := re.match(pattern, line, re.I))]
    if not found and not re.search(r"(?mi)^\W*no findings\.?\W*$", text):
        sys.exit(f'{source}: no finding in the agreed form and no "No findings." line, so it cannot be read')
    return found


def run(kind, case_id, number="1"):
    if kind not in KINDS:
        sys.exit(f"no kind of run {kind!r}; use one of {', '.join(KINDS)}")
    case_dir, out = WORK / "cases" / case_id, WORK / "runs" / f"{kind}-{case_id}-{number}"
    if kind in ("second", "verify"):  # on the review an earlier skeptic run saved
        source = WORK / "runs" / f"{os.environ.get('KW_REVIEW_SECOND_OF', 'skeptic')}-{case_id}-{number}/review.md"
        found = findings_in(source, SEVERITY_FIRST)
    elif kind == "joined":
        found = [f for n in "123" for f in findings_in(WORK / f"runs/plain-{case_id}-{n}/review.md", PLACE_APART)]
    elif kind == "settle":
        source = WORK / "runs" / f"{os.environ.get('KW_REVIEW_SECOND_OF', 'flow')}-{case_id}-{number}"
        found = [(s.capitalize(), body) for s, body in findings_in(source / ("found.md" if (source / "found.md").exists() else "review.md"), FOUND_LINE)]
    elif kind == "listed":
        cases = load_cases()
        if case_id not in cases:
            sys.exit(f"no case {case_id} in {CASE_FILE}")
        case, scan = cases[case_id], scan_of(case_id)
    elif kind in ("replay", "single", "loop"):
        saved = saved_checks(case_id)
    out.mkdir(parents=True)
    tree, pack = case_dir / "tree", out / "pack"
    shutil.copytree(case_dir / "pack", pack)
    if kind in ("replay", "single", "loop", "remerge"):  # what the listed run left out is left out here too
        gaps = ["unlisted.failed", *(["unanswered.failed"] if kind == "remerge" else [])]  # the others answer again
        for gap in gaps:
            if (marker := WORK / f"runs/listed-{case_id}-1/{gap}").exists():
                shutil.copy(marker, out / gap)
    if kind in ("plain", "strong"):
        model = STRONG_MODEL if kind == "strong" else MODEL
        launch(out, "review", (HERE / "plain.md").read_text().format(PACK=pack, TREE=tree), tree, pack, agent=False, model=model)
        return
    if kind == "skeptic" or kind in PASSES:
        skill = SKILL.read_text().split("---\n", 2)[2]
        task = (HERE / "skeptic-task.md").read_text().format(PACK=pack, TREE=tree, PLAN=plan_of(tree, pack))
        part = (HERE / f"pass-{kind}.md").read_text() if kind in PASSES else ""
        launch(out, "review", skill + task + part, tree, pack, agent=False, docs=True)
        return
    if kind in ("walk", "flow", "team"):
        {"walk": walking, "flow": flow, "team": team}[kind](out, tree, pack)
        return
    if kind == "settle":
        settle(out, tree, pack, found)
        return
    if kind in ("second", "verify"):
        if found:
            (pack / "findings.md").write_text("\n".join(f"F{n:03} | {s.capitalize()} | {t.replace('**', '')}" for n, (s, t) in enumerate(found, 1)) + "\n")
            launch(out, kind, (HERE / {"second": "second-look.md", "verify": "verify.md"}[kind]).read_text().format(PACK=pack, TREE=tree), tree, pack, agent=False, docs=True)
        else:
            (out / f"{kind}.md").write_text("No findings to check.\n")
        return
    if kind == "listed":
        checking(out, tree, pack, numbered(listing(out, tree, pack, case, scan)))
        return
    if kind == "remerge":  # only the last step, on an earlier full run
        merge(out, tree, pack, [l for l in (WORK / f"runs/listed-{case_id}-1/review.md").read_text().splitlines() if l.startswith("- ")])
        return
    if kind in ("single", "loop"):
        checking(out, tree, pack, saved, size=len(saved) if kind == "single" else CHECK_BATCH, loop=kind == "loop")
        return
    if kind == "joined":
        merge(out, tree, pack, [f"- **{s.capitalize()} — `{place}`** (F{n:03}): {text}" for n, (s, place, text) in enumerate(found, 1)])
        return
    if kind == "replay":  # only the checking step, on the list an earlier run saved
        checking(out, tree, pack, saved)
        return
    reply = launch(out, "review", f"MODE: review\nTREE: {tree}\nPACK: {pack}", tree, pack, agent=True)
    if re.search(SERIOUS, reply):
        (pack / "findings.md").write_text(reply)
        launch(out, "verify", f"MODE: verify\nTREE: {tree}\nPACK: {pack}\nCheck only the critical and major findings.", tree, pack, agent=True)


SERIOUS = r"(?i)severity:\s*(critical|major)"


def id_blocks(reply):
    """Each "- id:" block of a v2 reply, by its id."""
    return {block.split("\n", 1)[0].strip(): block for block in re.split(r"(?m)^\s*(?:- )?id:[ \t]*", reply)[1:]}


def reviewed(reply):
    """True when the reviewer says it finished and every finding it counts is there."""
    count = re.search(r"(?m)^\W*FINDINGS:\s*(\d+)", reply)
    done = re.search(r"(?m)^\W*STATUS:\s*REVIEW_DONE\b(?!\s*\|)", reply)
    ids = len(re.findall(r"(?m)^\s*(?:- )?id:", reply))
    return bool(done and count) and int(count[1]) == ids == len(id_blocks(reply))  # an id used twice would hide a block


def unfinished(out):
    """Why a run cannot be counted, or None."""
    def reply(name):
        path = out / name
        return path.read_text().strip() if path.exists() else ""

    kind = out.name.split("-")[0]
    if failed := sorted(path.stem for path in out.glob("*.failed")):
        return f"FAILED at {', '.join(failed)}"
    if kind in ("listcheck", "listed", "replay", "remerge", "joined", "single", "loop"):
        complete = (out / "review.md").exists() or (out / "notes.md").exists()
    elif kind in ("second", "verify"):
        complete = bool(reply(f"{kind}.md"))
    elif kind == "v2":
        review = reply("review.md")
        serious = {name for name, block in id_blocks(review).items() if re.search(SERIOUS, block)}
        settled = {name for name, block in id_blocks(reply("verify.md")).items() if re.search(r"(?i)verdict:\s*(confirmed|refuted)\b(?!\s*\|)", block)}
        complete = reviewed(review) and serious <= settled
    else:
        complete = bool(reply("review.md"))
    return None if complete else "INCOMPLETE"


def report():
    totals = {}
    for out in sorted(p for p in (WORK / "runs").iterdir() if p.is_dir()):
        if why := unfinished(out):
            print(out.name, f"{why}, left out of the median")
            continue
        used = {log.stem: cost(log) for log in sorted(out.glob("*.jsonl"))}
        if unknown := [step for step, units in used.items() if units is None]:
            print(out.name, f"no usage figure for {', '.join(unknown)}, left out of the median")
            continue
        totals.setdefault(out.name.split("-")[0], []).append(sum(used.values()))
        print(out.name, {step: round(units, 1) for step, units in used.items()})
    for kind, values in totals.items():
        print(f"{kind}: {len(values)} runs, median {statistics.median(values):.1f}, total {sum(values):.1f}")


if __name__ == "__main__":
    {"prepare": prepare, "run": run, "report": report}[sys.argv[1]](*sys.argv[2:])
