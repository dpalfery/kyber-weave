#!/usr/bin/env python3
"""The part of a review that needs no model: free checks, matching questions and ready-made checks.

Usage: front.py <code-folder> <diff.patch> <output.json>

On its own it runs the free checks and keeps only what they say about the added lines. Runs ReSharper InspectCode and slopwatch on C#, and slop-scan on TypeScript and JavaScript. The code
folder is built in place, so give it a copy that no reviewer reads. A tool that cannot run is
reported in "failed": it never looks like a clean result.
KW_JB, KW_SLOPWATCH and KW_SLOP_SCAN name the three programs. KW_SLOP_SCAN has no default: it is the full path of slop-scan.js.
"""
import fnmatch, json, os, pathlib, re, subprocess, sys, tempfile, time, urllib.parse

JB = os.environ.get("KW_JB", str(pathlib.Path.home() / ".dotnet/tools/jb"))
SLOPWATCH = os.environ.get("KW_SLOPWATCH", "slopwatch")
SLOP_SCAN = os.environ.get("KW_SLOP_SCAN", "")
HERE = pathlib.Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parents[3] / "kw-skeptic"))
from skeptic import added_lines, header_path, hunk_rows, matches, repository_rules, unquote  # noqa: E402,F401  the new reviewer's own script

TRIGGERS = json.loads((HERE / "triggers.json").read_text())
TESTS = r"(^|/)[^/]*([Tt]ests?|__tests__)/|\.(spec|test)\.\w+$|_test\.\w+$"
CODE = r"\.(cs|ts|tsx|js|jsx|mjs|java|kt|go|rs|py|sql|vue|svelte)$"
# ReSharper rules that point at likely bugs or a misplaced file. The rest is style and is dropped.
BUG_RULES = set("""PossibleNullReferenceException AssignNullToNotNullAttribute PossibleInvalidOperationException AsyncVoidLambda
AsyncVoidMethod MethodSupportsCancellation PossiblyMistakenUseOfCancellationToken UsingOnTaskInsteadOfDisposableResult
AccessToDisposedClosure AccessToModifiedClosure ReturnOfUsingVariable ReturnOfTaskProducedByUsingVariable NotDisposedResource
ShortLivedHttpClient InconsistentlySynchronizedField InconsistentOrderOfLocks NonAtomicCompoundOperator
PossibleMultipleWriteAccessInDoubleCheckLocking PossibleMultipleEnumeration PossibleInvalidOperationExceptionCollectionWasModified
PossibleUnintendedQueryableAsEnumerable CollectionNeverUpdated.Local CollectionNeverQueried.Local DuplicateKeyCollectionInitialization
EmptyGeneralCatchClause PossibleIntendedRethrow ReturnValueOfPureMethodIsNotUsed MustUseReturnValue HeuristicUnreachableCode
ConditionIsAlwaysTrueOrFalse ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract ExpressionIsAlwaysNull FunctionRecursiveOnAllPaths
PossibleLossOfFraction IntDivisionByZero NonReadonlyMemberInGetHashCode VirtualMemberCallInConstructor SuspiciousTypeConversion.Global
EntityFramework.NPlusOne.Usage EntityFramework.UnsupportedServerSideFunctionCall CheckNamespace UnusedMember.Global
UnusedMember.Local UnusedParameter.Local UnusedVariable NotAccessedVariable.Local""".split())
SCRIPT = (".ts", ".tsx", ".js", ".jsx", ".mjs")


def questions(tree, files):
    """The question files that apply to the changed files, often-missed first."""
    packages = set()
    for manifest in [p for p in tree.rglob("package.json") if "node_modules" not in p.parts]:
        try:
            content = json.loads(manifest.read_text())
            declared = [content.get(key) or {} for key in ("dependencies", "devDependencies")]
            if not all(isinstance(names, dict) for names in declared):
                raise ValueError("a list of dependencies is not an object")
            packages |= {*declared[0], *declared[1]}
        except (ValueError, OSError, AttributeError) as error:
            print(f"questions: cannot read {manifest}: {error}", file=sys.stderr)
    chosen = {}
    for path in [HERE / "questions/often-missed.md", *sorted((HERE / "questions").glob("*/*.md"))]:
        head, body = path.read_text().split("\n", 1)
        rule = re.match(r"<!-- files: ([^|]+?)(?: \| needs: (\S+))? -->", head)
        if rule[1] == "*" or (not rule[2] or rule[2] in packages) and any(matches(f, rule[1].split(", ")) for f in files):
            chosen[path.stem] = body.strip()
    return chosen


def ready_checks(diff, hits):
    """Checks that follow from the text of the change alone, as (file, line, property, where to look)."""
    made, seen, row_files = [], {}, {}
    for current, new, line, row in hunk_rows(diff):
        if current:
            row_files[current] = new
        if current and row.startswith("+"):
            comment = re.match(r"\+\s*(//|/\*|\*|#(?!pragma|\[)|--)", row)
            for t in TRIGGERS:
                if comment and t["id"] != "silenced":  # a warning is silenced in a comment
                    continue
                key = (t["id"], current)
                test = re.search(TESTS, current)
                if (not test or t["id"] == "silenced") and seen.get(key, (0, 0))[0] < t.get("limit", 2) and line > seen.get(key, (0, -20))[1] + 15 and matches(current, t["files"].split()) and re.search(t["added"], row[1:]):
                    seen[key] = (seen.get(key, (0, 0))[0] + 1, line)
                    made.append((current, line, t["check"], t["where"]))
    added = added_lines(diff)
    for name, new in row_files.items():
        if re.search(TESTS, name) or not re.search(CODE, name, re.I):
            continue
        if new:
            made.append((name, 1, "This new file is in the project, layer and folder that the architecture documents give for what it does, and nothing that already exists does the same job", "AGENTS.md and architecture documents nearest the file; types with a similar name or purpose"))
        if len(added[name]) < 10:
            continue
        made.append((name, min(added[name]), "For each new behaviour in this file there is a test that would fail if it were removed, through the real dependency where a fake could hide the loss", "all test projects, changed or not"))
        made.append((name, min(added[name]), "Every existing test and every caller that relied on the old behaviour of this file still agrees with the new one", "tests and callers that are NOT in the diff, found by searching for the changed members"))
    for hit in hits:
        if hit["tool"] == "resharper" and hit["rule"] not in BUG_RULES:
            continue
        made.append((hit["file"], hit["line"], f"The static check {hit['rule']} is wrong or harmless here. It says: {hit['message']}", "the line itself and what follows from it"))
    return made


def solutions(tree, files):
    """Each solution with the changed files under it; the closest solution above a file owns it."""
    found = [p.relative_to(tree) for pattern in ("*.sln", "*.slnx") for p in tree.rglob(pattern) if "node_modules" not in p.parts]
    owned = {}
    for name in files:
        # A test folder beside the solution's folder ("server.tests" next to "server") belongs to it too.
        above = [s for s in found if s.parent == pathlib.Path(".") or name.startswith((s.parent.as_posix() + "/", s.parent.as_posix() + "."))]
        if above:
            owned.setdefault(max(above, key=lambda s: (len(s.parts), len(s.parent.as_posix()))), []).append(name)
    return owned


def resharper(tree, files):
    """The project's own analyzers stay off: its build already runs them, and Sonar's licence limits giving its output to an AI.

    One run at a time on a machine: parallel runs fail on JetBrains' shared licence file."""
    owned = solutions(tree, files)
    for solution, names in owned.items():
        with tempfile.TemporaryDirectory() as temp:
            out = pathlib.Path(temp) / "out.sarif"
            done = subprocess.run([JB, "inspectcode", str(tree / solution), "--include=" + ";".join(f"**/{pathlib.PurePath(n).name}" for n in names), f"-o={out}", "-f=Sarif", "-e=SUGGESTION",
                                   "--no-updates", "--jobs=6", f"--caches-home={temp}/cache", "--properties:NuGetAudit=false;TreatWarningsAsErrors=false;RunAnalyzers=false"],
                                  capture_output=True, text=True, timeout=1500)
            if not out.exists() or "No files to inspect were found" in done.stdout + done.stderr:
                raise RuntimeError(f"no report for {solution}: {(done.stdout + done.stderr)[-400:]}")
            for run in json.loads(out.read_text(encoding="utf-8-sig"))["runs"]:
                for hit in run["results"]:
                    where = (hit.get("locations") or [{}])[0].get("physicalLocation") or {}
                    if "region" not in where:  # about no line, so about no added line
                        continue
                    path = (tree / solution.parent / urllib.parse.unquote(where["artifactLocation"]["uri"])).resolve()
                    yield path, where["region"]["startLine"], hit["ruleId"], hit["level"], hit["message"]["text"]
    covered = {name for names in owned.values() for name in names}
    if missed := [name for name in files if name not in covered]:  # said after the others are reported
        raise RuntimeError(f"not inspected, no solution holds them: {', '.join(missed)}")


def slopwatch(tree, files):
    done = subprocess.run([SLOPWATCH, "analyze", "-d", str(tree), "--no-baseline", "-o", "json", "--fail-on", "error", "-p", *files],
                          cwd=tree, capture_output=True, text=True, timeout=300)
    report = json.loads(done.stdout[done.stdout.index("{"):])
    for hit in report.get("results") or report.get("violations") or []:
        yield (tree / hit["filePath"]).resolve(), hit["lineNumber"], hit["ruleId"], str(hit.get("severity")), hit["message"]


def slop_scan(tree, files):
    """Its report goes to a file: written to a pipe, slop-scan cuts it off at 64 KB."""
    if not os.path.isabs(SLOP_SCAN):  # node would run a file of this name from whatever folder it starts in
        raise RuntimeError("set KW_SLOP_SCAN to the full path of slop-scan.js")
    with tempfile.TemporaryFile("w+") as report:
        subprocess.run(["node", SLOP_SCAN, "scan", str(tree), "--json", "--ignore", "**/node_modules/**"], stdout=report, stderr=subprocess.PIPE, text=True, timeout=300)
        report.seek(0)
        found = json.load(report)["findings"]
    for hit in found:
        for place in hit.get("locations") or [{"path": hit.get("path"), "line": 1}]:
            yield (tree / place["path"]).resolve(), place.get("line", 1), hit["ruleId"], hit["severity"], f"{hit['message']}: {'; '.join(hit.get('evidence') or [])[:200]}"


def collect(tree, diff):
    tree, added = pathlib.Path(tree).resolve(), added_lines(diff)
    result = {"hits": [], "failed": {}, "seconds": {}}
    for tool, suffixes in ((resharper, (".cs",)), (slopwatch, (".cs", ".csproj", ".props", ".targets")), (slop_scan, SCRIPT)):
        names = [n for n, lines in added.items() if lines and n.lower().endswith(suffixes)]
        if not names:
            continue
        start = time.time()
        try:
            for path, line, rule, level, text in tool(tree, names):
                name = path.relative_to(tree).as_posix() if path.is_relative_to(tree) else str(path)
                if line in added.get(name, ()):
                    result["hits"].append({"tool": tool.__name__, "file": name, "line": line, "rule": rule, "level": level, "message": text})
        except (OSError, ValueError, KeyError, RuntimeError, subprocess.SubprocessError) as error:
            result["failed"][tool.__name__] = f"{type(error).__name__}: {error}"[:600]
        result["seconds"][tool.__name__] = round(time.time() - start)
    return result


if __name__ == "__main__":
    found = collect(sys.argv[1], pathlib.Path(sys.argv[2]).read_text())
    target = pathlib.Path(sys.argv[3])
    partial = target.with_name(target.name + ".partial")  # a scan that is stopped must not leave half a result
    partial.write_text(json.dumps(found, indent=1))
    partial.replace(target)
    print(sys.argv[3], len(found["hits"]), "hits", found["seconds"], "FAILED " + json.dumps(found["failed"]) if found["failed"] else "")
