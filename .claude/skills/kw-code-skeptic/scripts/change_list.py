#!/usr/bin/env python3
"""List every changed part of a change, and check that a review answered each one.

Usage: change_list.py list  <code-folder> (--diff <file> | --base <ref>)
       change_list.py check <code-folder> <list-file> <answers-file>

"list" prints one line for each changed function (M), changed test file (T) and other changed
file (D), so that nothing in the diff can be left out unnoticed. "check" prints every line that has
no usable answer and why, and exits 1 when there is one. It proves that a part was answered with
code that exists, not that the answer is right.
"""
import argparse, functools, os, pathlib, re, subprocess, sys

TESTS = re.compile(r"(^|/)[^/]*([Tt]ests?|__tests__)/|\.(spec|test)\.\w+$|_test\.\w+$|(^|/)test_[^/]*\.py$")
CODE = re.compile(r"\.(cs|ts|tsx|js|jsx|mjs|cjs|java|kt|go|rs|py|rb|php|swift|sql|vue|svelte|sh|ps1)$")
GENERATED = re.compile(r"(^|/)(package-lock\.json|packages\.lock\.json|yarn\.lock|pnpm-lock\.yaml|[^/]*\.min\.\w+|[^/]*\.snap|[^/]*\.g\.cs)$")
PART = 60  # changed lines in one answer; a longer function is asked about in parts

WORDS = r"(?!(?:if|for|foreach|while|switch|catch|using|lock|return|await|throw|new|else|do|try|function|typeof|yield|case|when|and|or|not|super|with)\b)"
DECLARATIONS = [re.compile(p) for p in (
    r"^\s*(?:async\s+)?def\s+(\w+)",
    r"^\s*(?:export\s+)?(?:default\s+)?(?:async\s+)?function\s*\*?\s*(\w+)",
    r"^\s*(?:pub(?:\([^)]*\))?\s+)?(?:async\s+)?fn\s+(\w+)",
    r"^\s*func\s+(?:\([^)]*\)\s*)?(\w+)",
    r"^\s*(?:export\s+)?(?:const|let|var)\s+(\w+)\s*(?::[^=]+)?=\s*(?:async\s*)?(?:function\b|\([^()]*\)\s*(?::[^=]+)?=>|\w+\s*=>|\($|(?:React\.)?(?:useCallback|useMemo|memo|forwardRef)\b)",
    r"^\s*(?:export\s+)?(?:default\s+)?(?:(?:public|private|protected|internal|static|sealed|abstract|partial|readonly|file|declare)\s+)*(?:class|record(?:\s+struct|\s+class)?|struct|interface|enum)\s+(\w+)",
    # a method with a return type or a modifier: C#, Java, TypeScript
    r"^\s*(?:(?:public|private|protected|internal|static|async|override|virtual|sealed|abstract|partial|new|extern|unsafe|get|set|readonly)\s+)+(?:[\w<>\[\],.?:()]+\s+)*?" + WORDS + r"(#?\w+)\s*(?:<[^()]*>)?\s*(?:\(|\{|=>|=(?!=))",
    r"^\s*" + WORDS + r"[\w<>\[\],.?]+\s+" + WORDS + r"(\w+)\s*(?:<[^()]*>)?\([^;]*$",
    r"^\s*" + WORDS + r"(#?\w+)\s*(?:<[^()]*>)?\([^;]*\)\s*(?::[^;]+)?\{\s*$",
    r"^\s*(\w+)\s*\(\)\s*\{",
)]


def git(tree, *args):
    return subprocess.run(["git", "-C", str(tree), *args], check=True, capture_output=True, text=True, errors="replace").stdout


def changes(diff):
    """File name, whether it was deleted, and the changed lines by their place in the new file."""
    for part in re.split(r"(?m)^(?=diff --git )", diff):
        first = part.split("\n", 1)[0]
        if not first.startswith("diff --git "):
            continue
        head, *_ = re.split(r"(?m)^@@ ", part, maxsplit=1)
        new, old = re.search(r"(?m)^\+\+\+ (?:b/)?(.+?)\t?$", head), re.search(r"(?m)^--- (?:a/)?(.+?)\t?$", head)
        moved = re.search(r"(?m)^rename to (.+)$", head)
        gone = bool(new and new[1] == "/dev/null")
        name = old[1] if gone else new[1] if new else moved[1] if moved else first.split(" b/")[-1]
        lines, line = [], 0
        for row in part[len(head):].splitlines():
            if hunk := re.match(r"@@ -\S+ \+(\d+)", row):
                line = int(hunk[1])
            elif row.startswith("+"):
                lines.append((line, row[1:]))
                line += 1
            elif row.startswith("-"):
                lines.append((max(line, 1), row[1:]))
            elif not row.startswith("\\"):
                line += 1
        yield name.strip('"'), gone, lines


COMMENT = re.compile(r"\s*(//|\*|/\*|#(?!region)|\[\w[^\]]*\]\s*$|@\w+)")
IMPORT = re.compile(r"\s*(using\s+(static\s+)?[\w.=<> ]+;|import\b|from\s+\S+\s+import\b|\}\s*from\s|namespace\b|package\b|[{}();,\s]*$)")
NOT_ONE = re.compile(r"\s*(new\s+[\w.<>\[\]]+\s*[({\[]|void\s+\w+\(\{)")  # a call that looks like a declaration


def declared(row):
    if NOT_ONE.match(row):
        return None
    for pattern in DECLARATIONS:
        if found := pattern.match(row):
            return found[1]
    return None


def member_at(code, number):
    """The function, or else the type, that holds a line: the nearest declaration above it with less indent."""
    if not code:
        return "top level", 1
    number = min(max(number, 1), len(code))
    if COMMENT.match(code[number - 1]):  # a comment or attribute belongs to what it stands above
        below = next((n for n in range(number, len(code) + 1) if code[n - 1].strip() and not COMMENT.match(code[n - 1])), number)
        number = below if declared(code[below - 1]) else number
    width = lambda row: len(row) - len(row.lstrip())
    limit, same = None, False
    for n in range(number, 0, -1):
        row = code[n - 1]
        if not row.strip() or COMMENT.match(row):
            continue
        if limit is None or width(row) < limit or same and width(row) == limit:
            if name := declared(row):
                return name, n
            if limit is None or width(row) < limit:
                limit, same = width(row), False
            # an opening brace or a wrapped parameter list belongs to a declaration with the same indent
            same = same or row.lstrip().startswith(("{", ")")) or n == number and row.lstrip().startswith("}")
    return "top level", 1


def parts(tree, diff):
    """Every changed part as (kind, file, line, what)."""
    found, skipped, written = {"M": [], "T": [], "D": []}, [], {}
    for name, gone, lines in changes(diff):
        if GENERATED.search(name):
            skipped.append(("SKIPPED", name, 1, "generated or lock file"))
        elif gone:
            found["D"].append((name, 1, "deleted file: nothing may still use it"))
        elif name.endswith((".md", ".mdx")):
            written.setdefault(os.path.dirname(name), []).append((name, lines[0][0] if lines else 1))
        elif not CODE.search(name):
            found["D"].append((name, lines[0][0] if lines else 1, "file that is not code"))
        elif TESTS.search(name):
            found["T"].append((name, lines[0][0] if lines else 1, "test file"))
        else:
            path = pathlib.Path(tree) / name
            code = path.read_text(errors="replace").splitlines() if path.is_file() else []
            members, imports = {}, all(IMPORT.match(text) for _, text in lines)
            for line, text in lines:
                if text.strip() and (imports or not IMPORT.match(text)):
                    members.setdefault(member_at(code, line), []).append(line)
            if not members:
                found["D"].append((name, 1, "moved, or only blank lines changed"))
            for (member, _), at in members.items():
                pieces = max(1, round(len(at) / PART))
                size = -(-len(at) // pieces)
                for piece in range(pieces):
                    note = f", part {piece + 1} of {pieces}" if pieces > 1 else ""
                    mine = at[piece * size:(piece + 1) * size]
                    found["M"].append((name, mine[0], f"{member}{note}, {len(mine)} changed lines"))
    for names in written.values():
        more = f"documentation, with {', '.join(os.path.basename(n) for n, _ in names[1:])}" if len(names) > 1 else "documentation"
        found["D"].append((*names[0], more))
    return skipped + [(f"{kind}{n:03}", *one) for kind in "MTD" for n, one in enumerate(found[kind], 1)]


def show(part):
    number, name, line, what = part
    return f"{number} | {name}:{line} | {what}"


def read_answers(text):
    """Answers by number, each a set of named fields. The last answer to a number counts."""
    answers = {}
    for block in re.split(r"(?m)^(?=\W*[MTD]\d{3}\b)", text):
        if number := re.match(r"\W*([MTD]\d{3})\b", block):
            fields = re.findall(r"(?ms)^\W*(MUST|VERDICT|PROOF|TESTS|UNTESTED)\W*?:\W*?[ \t]*(.*?)(?=^\W*(?:MUST|VERDICT|PROOF|TESTS|UNTESTED)\W*?:|^#|\Z)", block)
            answers[number[1]] = {k: v.strip().strip("*").strip() for k, v in fields}
    return answers


@functools.lru_cache(None)
def every_file(tree):
    found = []
    for folder, below, names in os.walk(tree):
        below[:] = [b for b in below if b not in ("node_modules", ".git", "bin", "obj", "dist")]
        found += [pathlib.Path(folder, n) for n in names]
    return found


@functools.lru_cache(None)
def squeezed(path):
    return re.sub(r"\s+", "", path.read_text(errors="replace"))


def cited(tree, text):
    """The file of the first "path:line | code" whose code really is in that file, else None."""
    root = pathlib.Path(tree).resolve()
    for row in text.splitlines():
        if not (found := re.match(r"[\s`*\-]*([^|`]+?):(\d+)[\d,:\s–-]*`?\s*\|\s*(.+)$", row)):
            continue
        name, code = found[1].strip(), re.sub(r"\s+", "", found[3].strip().strip("`"))
        path = (root / name).resolve()
        if not path.is_file():
            ends = [f for f in every_file(root) if str(f).endswith("/" + name)]
            path = ends[0].resolve() if len(ends) == 1 else path
        if len(code) >= 4 and path.is_relative_to(root) and path.is_file() and code in squeezed(path):
            return str(path.relative_to(root))
    return None


def problem(tree, number, answer, gone=False):
    """Why an answer cannot be accepted, or None."""
    if not answer:
        return "no answer"
    verdict = re.match(r"\W*(holds|broken)\b", answer.get("VERDICT", ""), re.I)
    if not verdict:
        return "VERDICT must be holds or BROKEN"
    if len(answer.get("MUST", "")) < 15:
        return "MUST does not say what this part has to do"
    if gone and len(answer.get("PROOF", "")) < 15:
        return "PROOF does not say what was searched for the deleted file"
    if not gone and not cited(tree, answer.get("PROOF", "")):
        return "PROOF needs path:line | code, copied exactly from that file"
    if number[0] != "M":
        return None
    tests, untested = answer.get("TESTS", ""), answer.get("UNTESTED", "")
    if not untested:
        return "UNTESTED is missing: name the cases no test proves, or write none"
    if re.match(r"\W*not needed\W+\w", tests, re.I):
        return None
    if re.match(r"\W*none\b", tests, re.I):
        return "no test is named, so UNTESTED must name the cases" if re.match(r"\W*none\b", untested, re.I) else None
    place = cited(tree, tests)
    if not place:
        return "TESTS needs path:line | the test's name or assertion, copied exactly, or none, or not needed: and why"
    return None if TESTS.search(place) else "TESTS must point at a test file"


def check(tree, listed, text):
    """The listed lines without a usable answer, each with the reason."""
    answers = read_answers(text)
    return [(row, why) for row in listed if (why := problem(tree, row[:4], answers.get(row[:4]), "deleted file:" in row))]


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    make = commands.add_parser("list")
    make.add_argument("tree")
    source = make.add_mutually_exclusive_group(required=True)
    source.add_argument("--diff")
    source.add_argument("--base")
    look = commands.add_parser("check")
    for name in ("tree", "list", "answers"):
        look.add_argument(name)
    args = parser.parse_args()
    if args.command == "list":
        diff = pathlib.Path(args.diff).read_text(errors="replace") if args.diff else git(args.tree, "diff", "--merge-base", args.base)
        print("\n".join(map(show, parts(args.tree, diff))))
        return 0
    listed = [row for row in pathlib.Path(args.list).read_text().splitlines() if re.match(r"[MTD]\d{3} \| ", row)]
    left = check(args.tree, listed, pathlib.Path(args.answers).read_text())
    for row, why in left:
        print(f"{row} -> {why}")
    print(f"{len(listed) - len(left)} of {len(listed)} answered", file=sys.stderr)
    return 1 if left or not listed else 0


if __name__ == "__main__":
    sys.exit(main())
