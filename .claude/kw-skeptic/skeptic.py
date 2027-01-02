#!/usr/bin/env python3
"""The bookkeeping of a kw-skeptic review. It starts no model and no harness, and writes only in its own work folder.

Usage: skeptic.py prepare --request <file or -> [--repo <folder>] [--base <branch>] [--plan <file>]...
       skeptic.py number <work folder> [--go-on]
       skeptic.py report <work folder> [--go-on] [--alone]

"prepare" saves the change, cuts it into one assignment for each worker and prints a "start:" line for each.
"number" puts the findings of all workers in one list, without who found them or how bad they called them, and prints the "start:" line of the settler.
"report" checks the settler's answer and prints the finished review.
A worker whose answer is missing or cannot be read gets an "again:" line; --go-on continues without it, and the report says so.
"""
import argparse, fnmatch, functools, hashlib, json, pathlib, re, subprocess, sys, tempfile, time

HERE = pathlib.Path(__file__).resolve().parent
PARTS = ("plan", "code", "tests", "docs")
SEVERITIES = ("Critical", "Major", "Minor")
ITEM_TOKENS = 50_000  # one assignment holds about this much of the change, at four characters a token
WHOLE_FILE = 400  # a changed file up to this many lines is handed over whole
WHOLE_CHARS = 40_000  # unless it is longer than this, as an index with a paragraph on each line is
AROUND = 60  # lines handed over around each change in a longer file
AROUND_DOCS = 10  # the same for a document, where one line can be a whole paragraph or table row
PLAN_FILE = re.compile(r"^docs/(?:archive/)?(?:plans|specs|todo|adr)/(?!README)")
FOUND = re.compile(r"(?mi)^\s*[-*] \*\*(critical|major|minor)\*\* — (`[^`]+`.*)$")
NOTHING = re.compile(r"(?mi)^\W*no findings\.?\W*$")
SETTLED = re.compile(r"(?mi)^\W*((?:F\d+[ ,]*)+)\|\W*(critical|major|minor|dropped)\W*\| (.+)$")
LAST_LINE = "End of your assignment."
CHECK_FAILED = (OSError, subprocess.SubprocessError, ValueError, KeyError, TypeError, AttributeError)  # the documentation check did not run, or answered in another form


def unquote(name):
    """A path as Git writes it in a diff: in quotes, with escaped bytes, when it has unusual characters."""
    if len(name) > 1 and name.startswith('"') and name.endswith('"'):
        return name[1:-1].encode().decode("unicode_escape").encode("latin-1").decode("utf-8", "replace")
    return name


def on_one_line(name):
    """A path as the workers see and repeat it. What would end a line or a code span is escaped, and the backslash too, so two files never look the same."""
    return re.sub(r"[\x00-\x1f\x7f\x85\u2028\u2029\\`]", lambda c: r"\x60" if c[0] == "`" else c[0].encode("unicode_escape").decode(), name)


def header_path(row):
    """The file a "--- " or "+++ " header names, with or without Git's a/ or b/, or None for /dev/null."""
    name = unquote(row[4:].split("\t")[0])
    if name == "/dev/null":
        return None
    return name[2:] if name.startswith(("a/", "b/")) else name


def hunk_rows(diff):
    """Each row inside a hunk as (file, whether the file is new, its line after the change, row). A deleted file is None.

    A hunk is as long as its "@@" line says. That tells the header of the next file from a removed or
    added row that looks like one, also in a plain "diff -u" patch.
    """
    name, new, line, old_left, new_left = None, False, 0, 0, 0
    for row in diff.splitlines():
        if old_left > 0 or new_left > 0:
            yield name, new, line, row
            if not row.startswith("\\"):
                old_left -= not row.startswith("+")
                new_left -= not row.startswith("-")
                line += not row.startswith("-")
        elif row.startswith("--- "):
            new = header_path(row) is None
        elif row.startswith("+++ "):
            name = header_path(row)
        elif hunk := re.match(r"@@ -\d+(?:,(\d+))? \+(\d+)(?:,(\d+))? @@", row):
            old_left, line, new_left = int(hunk[1] or 1), int(hunk[2]), int(hunk[3] or 1)


def added_lines(diff):
    """File name to the set of line numbers the change adds."""
    files = {}
    for name, _, line, row in hunk_rows(diff):
        if name:
            lines = files.setdefault(name, set())
            if row.startswith("+"):
                lines.add(line)
    return files


def matches(name, patterns):
    """True when a file matches one of the patterns; a pattern without a folder matches the name alone."""
    path = pathlib.PurePosixPath(name)
    path = path.with_suffix(path.suffix.lower())  # "Program.CS" is as much C# as "Program.cs"
    name = path.as_posix()
    return any(fnmatch.fnmatch(name if "/" in p else path.name, p.replace("**/", "*")) for p in patterns)


def repository_rules(text, files):
    """The parts of a REVIEW.md that fit the changed files.

    Reads the table under "By technology" (name, file patterns in backticks, section numbers) and, when the
    file has one, a "Questions by technology" section with a heading for each technology in that table.
    """
    parts = [(p.splitlines()[0], p) for p in re.split(r"(?m)^(?=#{2,4} )", text) if p.startswith("#")]
    table = next((p for head, p in parts if head.strip("# ").lower() == "by technology"), "")
    names, wanted = [], {1, 3, 10, 11}
    rows = re.findall(r"(?m)^\| *([\w-]+) *\|([^|]+)\|([^|]+)\|", table)
    for row in rows:
        if any(matches(f, re.findall(r"`([^`]+)`", row[1])) for f in files):
            names.append(row[0])
            wanted |= {int(n) for n in re.findall(r"\d+", re.sub(r"\(.*?\)", "", row[2]))}
    if not rows:  # no table: every numbered section may apply
        wanted = set(range(1, 100))
    keep, inside = [], False
    for head, part in parts:
        level, title = len(head) - len(head.lstrip("#")), head.strip("# ").lower()
        if level <= 3:
            inside = title == "questions by technology"
        number = re.match(r"(\d+)\.", title)
        if title in ("ground rules", "what not to flag", "scope discipline", "severity overrides") or number and int(number[1]) in wanted or level == 4 and inside and title in names:
            keep.append(part)
    return "".join(keep), names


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
    """One item for each changed file, as (part, title, change, name). A very large change is cut between hunks."""
    items = []
    for chunk in re.split(r"(?m)^(?=diff --git )", diff):
        head, *hunks = re.split(r"(?m)^(?=@@ )", chunk)
        named = {row[:4]: header_path(row) for row in head.splitlines() if row.startswith(("--- ", "+++ "))}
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
        own = kept and kept.is_file() and kept.resolve() == tree.resolve() / name  # a link can lead out of the repository; Git shows where it points
        source = kept.read_text(errors="replace").split("\n") if own else None
        shown = on_one_line(name)
        for n, piece in enumerate(pieces, 1):
            title = shown + (" (deleted)" if not named.get("+++ ") else "") + (f", part {n} of {len(pieces)}" if len(pieces) > 1 else "")
            items.append((part, title, f"```diff\n{(in_place(source, piece, AROUND_DOCS if part == 'docs' else AROUND) if source else ''.join(piece)).rstrip()}\n```", shown))
    return items


def without_lines(diff):
    """The changed files that no worker gets to read: binary, empty, only moved, only another mode, or a lock file."""
    names = []
    for chunk in re.split(r"(?m)^(?=diff --git )", diff)[1:]:
        head, *hunks = re.split(r"(?m)^(?=@@ )", chunk)
        first, *rows = head.splitlines()
        moved = next((row.split(" to ", 1)[1] for row in rows if row.startswith(("rename to ", "copy to "))), None)
        twice = first.removeprefix("diff --git ")  # "a/x b/x": the same name two times, unless the file moved
        name = unquote(moved) if moved else unquote(twice[:len(twice) // 2])[2:]
        if not hunks or not part_of(name):
            names.append(on_one_line(name))
    return names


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
    names = [path for path in added_lines(diff) if path.endswith(".md") and PLAN_FILE.search(path)]
    names += [path for path in re.findall(r"docs/[\w./-]+\.md", request) if PLAN_FILE.search(path)]
    for number in re.findall(r"\bADR[ -]?(\d+)", request):
        names += [str(path.relative_to(tree)) for path in sorted((tree / "docs/adr").glob(f"{int(number):04}-*.md"))]
    inside = lambda path: all(path.is_relative_to(folder) for folder in ((tree / "docs").resolve(), tree.resolve()))  # "docs/plans/../../x.md" is no plan
    return [name for name in dict.fromkeys(names) if (tree / name).is_file() and inside((tree / name).resolve())]


def repeated(diff, tree):
    """What the documentation check says about the changed lines: statements that stand in two places, or may disagree."""
    added = {name: lines for name, lines in added_lines(diff).items() if name.endswith(".md")}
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


def padded(token):
    """An id as it was handed out: "B1" is B01 and "C7" is C007."""
    return re.sub(r"^([BCF])0*(\d+)", lambda m: f"{m[1]}{int(m[2]):0{2 if m[1] == 'B' else 3}}", token)


def squeeze(text):
    return re.sub(r"\s+", "", text)


@functools.lru_cache(maxsize=16)
def squeezed(path, changed):
    """A file without its spacing, kept for the next quote from it. "changed" is its stamp, so that an edited file is read again."""
    return squeeze(path.read_text(errors="replace"))


def file_of(tree, place):
    """The file that a place such as "src/A.cs:12" names."""
    return (tree / re.sub(r":[\d,\s-]*$", "", place.strip("` "))).resolve()


def quoted(tree, place, code):
    """True when the quoted code really is in the file it names, whatever its spacing."""
    path, wanted = file_of(tree, place), squeeze(code.strip(" `"))
    try:
        return bool(wanted) and path.is_relative_to(tree.resolve()) and path.is_file() and wanted in squeezed(path, stamp(path))
    except OSError:  # it went away just now
        return False


def listed_findings(found):
    return ("\n".join(f"- **{severity}** — {body}" for severity, body in found) or "No findings.") + "\n"


def text_of(name):
    return (HERE / f"{name}.md").read_text()


def material(tree, pack, hint=""):
    """Where the change is, and the repository's rules that fit it."""
    rules = repository_rules((pack / "rules.md").read_text(), list(added_lines((pack / "diff.patch").read_text(errors="replace"))))[0]
    return f"\n# Where things are\n\nThe code after the change: `{tree}`. The whole change: `{pack}/diff.patch`. The request: `{pack}/request.md`. In a list, `+` is an added line and `-` a removed one.{hint}\n\n# The rules of this repository that fit this change\n\n{rules or 'None were found.'}\n\n"


def assignments(tree, pack, intro, checks, hint="", plans=(), repeats=None):
    """What each worker gets, as (name, part, text, files): one for the plan, and one for each list of code, tests and documents."""
    diff, request = (pack / "diff.patch").read_text(errors="replace"), (pack / "request.md").read_text()
    about = material(tree, pack, hint) + "# Your list\n\n"
    items = walk_items(diff, tree)
    changed = "The changed files:\n\n" + "\n".join([*(f"- `{title}`" for _, title, *_ in items), *(f"- `{name}`, without lines to read" for name in without_lines(diff))])
    named = "\n".join(f"- `{name}`" for name in dict.fromkeys([*plans, *plans_of(diff, request, tree)])) or "None was found. Use the request."
    jobs = [("plan1", "plan", f"{request}\n## The plans and decision records\n\n{named}\n\n{changed}", [])]
    for part in PARTS[1:]:
        lists = lists_of([item[1:] for item in items if item[0] == part])
        if part == "docs" and not lists:  # a change without documents can still make one wrong
            lists = [[]]
        for n, some in enumerate(lists, 1):
            jobs.append((f"{part}{n}", part, "\n\n".join(f"## {title}\n\n{change}" for title, change, _ in some) + (f"\n\n{changed}{(repeats or repeated)(diff, tree)}" if part == "docs" and n == 1 else ""), list(dict.fromkeys(file for *_, file in some))))
    return [(name, part, f"{intro}\n# Your part\n\n{checks[part]}\n{about}{mine}", files) for name, part, mine, files in jobs]


def numbered(found):
    """Number to (severity, body) for each different finding. Sorted by place, so the order does not show who found it."""
    severity_of = {}
    for severity, body in found:
        severity_of.setdefault(body, severity)
    return {f"F{n:03}": (severity_of[body], body) for n, body in enumerate(sorted(severity_of), 1)}


def settlement(tree, pack, reports):
    """What the settler gets: the reports without their severity."""
    return f"{text_of('settler')}{material(tree, pack)}# The reports\n\n" + "\n".join(f"{number} | {body}" for number, (_, body) in reports.items()) + "\n"


def proven(tree, pack, place, copied):
    """True when the copied line is in the code or in what the review was given. What a worker wrote proves nothing."""
    name = re.sub(r":[\d,\s-]*$", "", place.strip("` "))
    path, given = (tree / name).resolve(), [pack.resolve() / source for source in ("request.md", "rules.md", "diff.patch")]
    if path.is_relative_to(pack.resolve()):
        return path in given and quoted(pack, name, copied)
    return quoted(tree, name, copied) or pack.resolve() / name in given and quoted(pack, name, copied)


def unused(tree, text, files):
    """True when the text names code in backticks that no file has, except the files the reports are about and what Git ignores."""
    names = [name for name in re.findall(r"`([^`]+)`", text) if len(re.sub(r"\W", "", name)) > 2]
    if not names:
        return False
    done = subprocess.run(["git", "-C", str(tree), "grep", "--untracked", "-lzIF", *(part for name in names for part in ("-e", name))], capture_output=True, text=True, errors="replace")
    return done.returncode in (0, 1) and all((tree / name).resolve() in files for name in done.stdout.split("\0") if name)


def without_fix(text):
    """A settled finding as (what goes wrong, the fix). The last " | " parts them, unless it is inside code."""
    end = re.sub(r"(?<!`)(`+)(?!`).+?(?<!`)\1(?!`)", lambda code: "x" * len(code[0]), text).rfind(" | ")
    return (text, "") if end < 0 else (text[:end], text[end + 3:])


def settled(reply, reports, tree, pack):
    """The findings that stand, what was dropped, and the numbers left as they were reported.

    A report that the settler forgot, or dropped without proof, stays. "wrong" needs a line of the file the report is about,
    "handled" and "chosen" a line of any file, and "nobody" the text that was searched for and is in no other file.
    """
    place_of = lambda number: re.match(r"`([^`]+)`", reports[number][1])[1]
    waiting, kept, dropped = dict(reports), [], []
    for numbers, verdict, rest in SETTLED.findall(reply):
        mine = [n for n in dict.fromkeys(map(padded, re.findall(r"F\d+", numbers))) if n in waiting]
        place, _, text = rest.partition(" | ")
        if not mine or not text.strip():
            continue
        if verdict.lower() == "dropped":
            reason, (place, _, proof) = place.strip("*` ").lower(), text.partition(" | ")
            copied = m[2] if (m := re.match(r"(`+)(.+?)\1", proof.strip())) else proof
            if reason == "wrong":
                mine = [n for n in mine if file_of(tree, place_of(n)) == file_of(tree, place)]
            shown = len(re.sub(r"\W", "", copied)) > 5 and proven(tree, pack, place, copied)
            if not (reason == "nobody" and unused(tree, proof, {file_of(tree, place_of(n)) for n in mine}) or reason in ("wrong", "handled", "chosen") and shown):
                continue
            dropped += [f"- {n}, {reason}: {reports[n][1]} — {place.strip('` ')}: {proof.strip()}" for n in mine]
        else:
            place = place.strip("` ")
            others = [f"`{other}`" for other in dict.fromkeys(map(place_of, mine)) if other != place]
            text, fix = without_fix(text)
            kept.append((verdict.capitalize(), f"`{place}`: {text}{f' Fix: {fix}' if fix else ''} ({', '.join(mine)}{'; reported at ' + ', '.join(others) if others else ''})"))
        for number in mine:
            del waiting[number]
    kept += [(severity, f"{body} ({number}, as reported)") for number, (severity, body) in waiting.items()]
    return sorted(kept, key=lambda finding: SEVERITIES.index(finding[0])), dropped, list(waiting)


def blocked(why):
    print(f"STATUS: BLOCKED — {why}")
    sys.exit(2)


def git(repo, *args):
    done = subprocess.run(["git", "-C", str(repo), *args], capture_output=True, text=True, errors="replace")
    if done.returncode:
        blocked(f"git {args[0]} failed in {repo}: {done.stderr.strip()}")
    return done.stdout


def untracked(repo):
    return [name for name in git(repo, "ls-files", "--others", "--exclude-standard", "-z").split("\0") if name]


def stamp(path):
    """Changes with every write to the file; None for a file that is gone."""
    try:
        found = path.lstat()
    except OSError:
        return None
    return found.st_size, found.st_mtime_ns, found.st_ctime_ns


def state_of_code(repo):
    """Changes when anything in the repository changes that Git does not ignore."""
    files = [(name, stamp(repo / name)) for name in untracked(repo)]
    return hashlib.sha256((git(repo, "rev-parse", "HEAD") + git(repo, "diff", "--binary", "HEAD") + repr(files)).encode()).hexdigest()


def work_folder(repo):
    """A new folder in the repository's ignored scratch folder, or outside the repository when it has none."""
    if subprocess.run(["git", "-C", str(repo), "check-ignore", "-q", ".agent_scratchpad/x"], capture_output=True).returncode:
        return pathlib.Path(tempfile.mkdtemp(prefix="kw-skeptic-")).resolve()
    parent = repo / ".agent_scratchpad/kw-skeptic"
    parent.mkdir(parents=True, exist_ok=True)
    return pathlib.Path(tempfile.mkdtemp(prefix=time.strftime("%Y%m%d-%H%M%S-"), dir=parent))


def start_line(work, name, word="start"):
    return f"{word}: {name} | Your assignment: {work}/{name}.md. Your answer: {work}/{name}.answer.md."


def assign(work, name, text):
    (work / f"{name}.md").write_text(f"{text.rstrip()}\n\n{LAST_LINE}\n")


def saved(work):
    try:
        return json.loads((work / "state.json").read_text())
    except (OSError, ValueError):
        blocked(f"{work} is not a folder that prepare made")


def save(work, state):
    (work / "state.json").write_text(json.dumps(state, indent=1))


def prepare(args):
    repo = pathlib.Path(git(args.repo, "rev-parse", "--show-toplevel").strip()).resolve()
    if args.request == "-":
        request = sys.stdin.read()
    elif pathlib.Path(args.request).is_file():
        request = pathlib.Path(args.request).read_text()
    else:
        blocked(f"the request {args.request} is not a file; give text on standard input with --request -")
    if not request.strip():
        blocked("the request is empty")
    plans = []
    for plan in args.plan:
        found = next((path.resolve() for path in (pathlib.Path(plan), repo / plan) if path.is_file()), None)
        if not found:
            blocked(f"there is no plan {plan}")
        plans.append(str(found.relative_to(repo)) if found.is_relative_to(repo) else str(found))
    base = args.base or git(repo, "symbolic-ref", "--short", "refs/remotes/origin/HEAD").strip()
    start = git(repo, "merge-base", base, "HEAD").strip()
    diff = git(repo, "-c", "core.quotePath=true", "diff", "--no-ext-diff", "--no-color", "--src-prefix=a/", "--dst-prefix=b/", start)
    notes = [f"Git does not track `{name}`, so it was not reviewed." for name in untracked(repo)]
    new = len(notes)
    notes += [f"`{name}` has no lines to review: it is binary, empty or a lock file, or only its name or mode changed." for name in without_lines(diff)]
    if not diff.strip():
        blocked(f"nothing changed since {base}" + (f"; {new} new files are not added to Git" if new else ""))
    before, work = state_of_code(repo), work_folder(repo)
    (work / "diff.patch").write_text(diff)
    (work / "request.md").write_text(request.rstrip() + "\n")
    rules = subprocess.run(["git", "-C", str(repo), "show", f"{start}:REVIEW.md"], capture_output=True, text=True, errors="replace")
    (work / "rules.md").write_text("" if rules.returncode else rules.stdout)
    if rules.returncode:
        notes.append("The base has no REVIEW.md, so the review used no rules of this repository.")

    def repeats(diff, tree):
        try:
            return repeated(diff, tree)
        except CHECK_FAILED as error:
            notes.append(f"The check for statements that stand in two documents did not run ({type(error).__name__}).")
            return ""

    jobs = assignments(repo, work, text_of("reviewer"), {part: text_of(part) for part in PARTS}, plans=plans, repeats=repeats)
    for name, _, text, _ in jobs:
        assign(work, name, text)
    save(work, {"repo": str(repo), "code": before, "workers": [name for name, *_ in jobs], "lists": {name: files for name, *_, files in jobs}, "failed": [], "notes": notes, "odd": [], "reports": None})
    print(f"work: {work}")
    print("\n".join(start_line(work, name) for name, *_ in jobs))


def answer_of(work, name):
    """A worker's findings, the lines that look like one but are not in the agreed form, and whether the answer can be used."""
    path = work / f"{name}.answer.md"
    text = path.read_text(errors="replace") if path.is_file() else ""
    found = [(severity.capitalize(), body) for severity, body in FOUND.findall(text)]
    odd = [line.strip() for line in text.splitlines() if re.match(r"(?i)\s*(?:[-*]|\d+\.)\s|\W*(?:critical|major|minor)\b\s*[:*`—–|(-]", line) and not FOUND.match(line) and not NOTHING.match(line)]
    return found, odd, bool(found or NOTHING.search(text))


def left_out(work, name, lists, tree):
    """The files on a worker's list that its answer does not name, in a heading or as the place of a finding.

    The files of all lists are looked for together, the longest name first: "docs/a.md notes.md" does not name "docs/a.md".
    """
    path = work / f"{name}.answer.md"
    lines = path.read_text(errors="replace").splitlines() if path.is_file() else []
    text = "\n".join(found[2].split("`")[1] if (found := FOUND.match(line)) else line for line in lines if re.match(r" {0,3}#", line) or FOUND.match(line)).replace(f"{tree}/", "")
    known = "|".join(map(re.escape, sorted({file for files in lists.values() for file in files}, key=len, reverse=True)))
    named = re.findall(rf"(?<![^\s`\"'(<\[*#:,;])(?:\./)?({known})(?![^\s`\"'()>\]*#:,;.]|\.\w)", text)
    return [file for file in lists[name] if file not in named]


def number(args):
    work = args.work.resolve()
    state = saved(work)
    answers = {name: answer_of(work, name) for name in state["workers"]}
    unread = [name for name, (_, odd, usable) in answers.items() if odd or not usable]
    lists = state.get("lists", {})  # an older script kept none
    skipped = {name: left for name in lists if answers[name][2] and (left := left_out(work, name, lists, state["repo"]))}
    if (unread or skipped) and not args.go_on:
        for name in answers:
            if name in unread:
                print(start_line(work, name, "again"))
            elif name in skipped:
                print(start_line(work, name, "again"), f"It does not name these files yet. Do only these, and add them to it: {', '.join(f'`{file}`' for file in skipped[name])}")
        return
    state["failed"] = [name for name, (*_, usable) in answers.items() if not usable] + [f"{name} left out {', '.join(left)}" for name, left in skipped.items()]
    state["odd"] = [f"{name} wrote a line that is not in the agreed form: {line}" for name, (_, odd, _) in answers.items() for line in odd]
    reports = state["reports"] = numbered([finding for found, *_ in answers.values() for finding in found])
    save(work, state)
    if reports:
        assign(work, "settle", settlement(pathlib.Path(state["repo"]), work, reports))
        print(start_line(work, "settle"))
    else:
        print("No findings to settle. Run report.")


def report(args):
    work = args.work.resolve()
    state = saved(work)
    reports, repo, failed, notes = state["reports"], pathlib.Path(state["repo"]), list(state["failed"]), list(dict.fromkeys(state["notes"] + state.get("odd", [])))  # an older script kept both in "notes"
    if reports is None:
        blocked("the findings are not numbered yet; run number first")
    answer = work / "settle.answer.md"
    kept, dropped, waiting = settled(answer.read_text(errors="replace") if answer.is_file() else "", {number: tuple(report) for number, report in reports.items()}, repo, work)
    if reports and len(waiting) == len(reports):
        if not args.go_on:
            print(start_line(work, "settle", "again"))
            return
        failed.append("settle")
    elif waiting:
        failed.append(f"settle left {', '.join(waiting)} as reported")
        notes.append(f"The settler did not settle {', '.join(waiting)}, or dropped it without proof. It stands as it was reported.")
    if state_of_code(repo) != state["code"]:
        failed.append("the code changed during the review")
    if args.alone:
        notes.append("One session did every part, because it could not start workers.")
    count = ", ".join(f"{sum(severity == wanted for severity, _ in kept)} {wanted.lower()}" for wanted in SEVERITIES)
    text = f"STATUS: {'INCOMPLETE — ' + ', '.join(failed) if failed else 'COMPLETE'}\n\nFINDINGS: {count}\n\n{listed_findings(kept)}\nDROPPED: {len(dropped)}\n" + "".join(f"{line}\n" for line in dropped)
    text += "\nNOTES\n" + "".join(f"- {note}\n" for note in notes) if notes else ""
    (work / "review.md").write_text(text)
    print(text, end="")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(required=True)
    first = commands.add_parser("prepare")
    first.add_argument("--repo", default=".")
    first.add_argument("--base")
    first.add_argument("--request", required=True)
    first.add_argument("--plan", action="append", default=[])
    first.set_defaults(run=prepare)
    for name, run in (("number", number), ("report", report)):
        command = commands.add_parser(name)
        command.add_argument("work", type=pathlib.Path)
        command.add_argument("--go-on", action="store_true")
        command.set_defaults(run=run)
    command.add_argument("--alone", action="store_true")
    args = parser.parse_args()
    args.run(args)


if __name__ == "__main__":
    main()
