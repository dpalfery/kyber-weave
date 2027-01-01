#!/usr/bin/env python3
"""Judge whole code reviews: split them into claims, judge each claim twice, match them to the known problems, score.

Usage: judge.py marked                        make the set "marked" from marked-claims.json
       judge.py split <set> <review.md ...>   make a set from saved reviews named <case-id>-run<number>.md
       judge.py judge <set>                   two blind judges, and a third on what they disagree on
       judge.py calibrate                     compare the judged set "marked" with the owner's marks.json
       judge.py match <set>                   match the judged claims to the known problems of each case
       judge.py score <set>                   the shares, the agreement and the cost

DESIGN.md says why. Set KW_REVIEW_EVAL to the work folder, prepared with review_eval.py, KW_REVIEW_CASES to the cases,
and KW_REVIEW_BUDGET to the most units to spend. A finished step is kept and not paid for again.
"""
import collections, concurrent.futures, hashlib, itertools, json, os, pathlib, re, sys, uuid

HERE = pathlib.Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent))
import review_eval

MODEL = os.environ.get("KW_JUDGE_MODEL", "claude-sonnet-5.6")  # not the reviewers' maker, so that it does not share their blind spots
BATCH = int(os.environ.get("KW_JUDGE_BATCH", "12"))  # claims for one agent
PARALLEL = int(os.environ.get("KW_JUDGE_PARALLEL", "6"))
YES_NO = ("yes", "no")
QUESTIONS = {"happens": YES_NO, "by_design": YES_NO, "severity": ("critical", "major", "minor", "nitpick"), "belongs": YES_NO,
             "area": ("plan", "standards", "tests", "bugs", "security", "maintainability")}
RARE = {"true": "no", "happens": "no", "by_design": "yes", "severity": "nitpick", "belongs": "no"}
GROUPS = ("wrong", "cannot tell", "by design", "cannot happen", "not this change's", "nitpick", "worth fixing")
FALSE = ("wrong", "by design", "cannot happen", "not this change's")
PICKS = ("fix", "nit", "never", "design", "wrong", "unsure")
MARKS_NEEDED = {12: 10, 11: 9, 10: 9}


def folder(name):
    if not re.fullmatch(r"\w[\w-]*", name):
        sys.exit(f"{name!r} cannot name a set")
    return review_eval.WORK / "judge" / name


def load(name, part):
    path = folder(name) / f"{part}.json"
    if not path.is_file():
        sys.exit(f"{path} is missing; make that step first")
    return json.loads(path.read_text())


def save(name, part, value):
    path = folder(name) / f"{part}.json"
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, indent=1, ensure_ascii=False) + "\n")


def rows(reply):
    """The JSON objects of a reply, one on each line."""
    found = []
    for line in reply.splitlines():
        try:
            row = json.loads(line.strip().removeprefix("- ").rstrip(","))
        except ValueError:
            continue
        if isinstance(row, dict):
            found.append(row)
    return found


def kept_answers(path, wanted, check):
    """The answers of a finished step, or None when they cannot be read or do not pass the check of today."""
    try:
        answers = json.loads(path.read_text())
    except (OSError, ValueError):
        return None
    whole = isinstance(answers, dict) and all(isinstance(row := answers.get(i), dict) and row.get("id") == i and check(row) for i in wanted)
    return answers if whole else None


def ask(name, case, step, prompt, sheet, wanted, check):
    """One agent's checked answers by id. It is asked once more for what is missing or cannot be read, then the step stops.

    An answer is kept under what was asked: after a change to the instructions, the claims, the model or the reviewed change, the agent is asked again.
    """
    if not re.fullmatch(r"\w[\w.-]*", case):  # the rule of load_cases
        sys.exit(f"{case!r} cannot name a case")
    tree, pack = (review_eval.WORK / "cases" / case / part for part in ("tree", "pack"))
    if not tree.is_dir():
        sys.exit(f"{tree} is missing; run review_eval.py prepare {case} first")
    (pack / f"{name}-{step}.md").write_text(sheet)
    text = (HERE / prompt).read_text()
    for key, value in {"PACK": str(pack), "TREE": str(tree), "SHEET": f"{name}-{step}.md", "PLAN": review_eval.plan_of(tree, pack)}.items():
        text = text.replace("{" + key + "}", value)
    change = [(pack / part).read_text(errors="replace") if (pack / part).is_file() else "" for part in ("diff.patch", "request.md")]
    asked = hashlib.sha256("\0".join((MODEL, text, sheet, *wanted, *change)).encode()).hexdigest()[:12]
    kept = folder(name) / "answers" / f"{case}-{step}-{asked}.json"
    if (answers := kept_answers(kept, wanted, check)) is not None:
        return answers
    out = review_eval.WORK / "runs" / f"judge-{name}-{case}"
    out.mkdir(parents=True, exist_ok=True)
    session, answers, log = str(uuid.uuid4()), {}, step
    while (out / f"{log}.jsonl").exists():  # an earlier try that stopped: its log stays, because it was paid for
        log += "-more"
    for turn in range(2):
        for row in rows(review_eval.launch(out, log, text, tree, pack, agent=False, model=MODEL, session=session)):
            if row.get("id") in wanted and check(row):
                answers[row["id"]] = row
        missing = [i for i in wanted if i not in answers]
        if not missing:
            kept.parent.mkdir(parents=True, exist_ok=True)
            kept.write_text(json.dumps(answers, indent=1, ensure_ascii=False) + "\n")
            return answers
        text = f"These have no answer in the form asked for: {', '.join(missing)}. Write their lines again, in exactly that form."
    sys.exit(f"{name} {case} {step}: no usable answer for {', '.join(missing)}")


def together(calls):
    """Run the calls side by side and give their results in order. One that stops lets the others finish and be kept."""
    with concurrent.futures.ThreadPoolExecutor(PARALLEL) as pool:
        waiting = [pool.submit(call) for call in calls]
        concurrent.futures.wait(waiting)
    return [each.result() for each in waiting]


# Claims

def number(claims):
    """Give the claims of each case ids in an order that does not show which review they came from."""
    claims = sorted(claims, key=lambda c: (c["case"], uuid.uuid5(uuid.NAMESPACE_URL, c["claim"]).hex, c["review"]))
    return [{"id": f"C{n:03}", **claim} for n, claim in enumerate(claims, 1)]


def marked():
    claims = json.loads((HERE / "marked-claims.json").read_text())
    save("marked", "claims", number([{**c, "case": c["review"].rsplit("-run", 1)[0]} for c in claims]))
    print(f"marked: {len(claims)} claims for {len({c['mark'] for c in claims})} marks")


def split(name, *reviews):
    if (folder(name) / "claims.json").exists():
        sys.exit(f"{name} is split already; the split is made once")

    def one(path):
        path = pathlib.Path(path)
        case = path.stem.rsplit("-run", 1)[0]
        if case not in review_eval.load_cases():
            sys.exit(f"{path.name}: no case {case}")
        tree, pack = (review_eval.WORK / "cases" / case / part for part in ("tree", "pack"))
        out = review_eval.WORK / "runs" / f"judge-{name}-{case}"
        out.mkdir(parents=True, exist_ok=True)
        kept = folder(name) / "answers" / f"{path.stem}-split.json"
        if not kept.is_file():
            sheet = f"{name}-{path.stem}.md"
            (pack / sheet).write_text(path.read_text())
            text = (HERE / "split.md").read_text().replace("{PACK}", str(pack)).replace("{SHEET}", sheet)
            found = rows(review_eval.launch(out, f"split-{path.stem}", text, tree, pack, agent=False, model=MODEL))
            claims = [r for r in found if isinstance(r.get("claim"), str) and r["claim"].strip() and isinstance(r.get("gap"), bool)]
            if not (claims and len(claims) == len(found) or found == [{"none": True}]):
                sys.exit(f"{path.name}: the split cannot be read")
            kept.parent.mkdir(parents=True, exist_ok=True)
            kept.write_text(json.dumps(claims, indent=1, ensure_ascii=False) + "\n")
        return [{"case": case, "review": path.stem, "claim": " ".join(c["claim"].split()), "gap": c["gap"]} for c in json.loads(kept.read_text())]

    claims = number(itertools.chain(*together([lambda path=path: one(path) for path in reviews])))
    save(name, "claims", claims)
    save(name, "reviews", sorted(pathlib.Path(path).stem for path in reviews))
    print(f"{name}: {len(claims)} claims from {len(reviews)} reviews, {sum(c['gap'] for c in claims)} of them missing test cases")


# Judging

def usable(row):
    """An answer in the form judge.md asks for. After "no" or "unsure" only the area is left to answer."""
    if row.get("true") not in ("yes", "no", "unsure") or row.get("area") not in QUESTIONS["area"] or not isinstance(row.get("why"), str):
        return False
    return row["true"] != "yes" or all(row.get(q) in allowed for q, allowed in QUESTIONS.items())


def disputed(a, b):
    """The questions two judges answered differently. The later ones count only when both call the claim true."""
    if a["true"] != b["true"]:
        return ["true"]
    return [q for q in (QUESTIONS if a["true"] == "yes" else ("area",)) if a[q] != b[q]]


def settle(a, b, c=None):
    """The final answer. The third judge breaks a tie; three different answers on "true" end as unsure."""
    if not disputed(a, b):
        return dict(a)
    votes = collections.Counter(judge["true"] for judge in (a, b, c))
    truth, count = votes.most_common(1)[0]
    if count == 1:
        return {**c, "true": "unsure", **{q: None for q in QUESTIONS if q != "area"}}
    agreeing = [judge for judge in (c, a, b) if judge["true"] == truth]
    final = dict(agreeing[0])
    for q in QUESTIONS if truth == "yes" else ("area",):
        answer, count = collections.Counter(judge[q] for judge in agreeing).most_common(1)[0]
        final[q] = answer if count > 1 else agreeing[0][q]
    return final


def group(answer):
    if answer["true"] != "yes":
        return "wrong" if answer["true"] == "no" else "cannot tell"
    if answer["by_design"] == "yes":
        return "by design"
    if answer["happens"] == "no":
        return "cannot happen"
    if answer["belongs"] == "no":
        return "not this change's"
    return "nitpick" if answer["severity"] == "nitpick" else "worth fixing"


def judge_claims(name, claims, turn=""):
    """Both judges on every claim, then a third on what they disagree on, each in its own session."""
    def batches(some):
        by_case = {}
        for claim in some:
            by_case.setdefault(claim["case"], []).append(claim)
        return [(case, n // BATCH + 1, part[n:n + BATCH]) for case, part in by_case.items() for n in range(0, len(part), BATCH)]

    def answers(who, some):
        def one(case, n, part):
            sheet = "".join(f"{c['id']} | {c['claim']}\n" for c in part)
            return ask(name, case, f"{who}{turn}-{n}", "judge.md", sheet, [c["id"] for c in part], usable)
        return [lambda batch=batch: one(*batch) for batch in batches(some)]

    first = answers("judge-a", claims)
    found = together(first + answers("judge-b", claims))
    a, b = ({k: v for part in half for k, v in part.items()} for half in (found[:len(first)], found[len(first):]))
    split_on = [c for c in claims if disputed(a[c["id"]], b[c["id"]])]
    third = {k: v for part in together(answers("judge-c", split_on)) for k, v in part.items()}
    return {c["id"]: {"a": a[c["id"]], "b": b[c["id"]], "c": third.get(c["id"]),
                      "final": settle(a[c["id"]], b[c["id"]], third.get(c["id"]))} for c in claims}


def judge(name):
    claims = load(name, "claims")
    save(name, "judged", judge_claims(name, claims))
    print(f"{name}: {len(claims)} claims judged, {sum(1 for j in load(name, 'judged').values() if j['c'])} by a third judge")


# The owner's marks

def picks(answer):
    """Every pick on the sheet that fits a judge's answer. "Cannot tell" fits none."""
    if answer["true"] != "yes":
        return {"wrong"} if answer["true"] == "no" else set()
    fits = {pick for pick, hit in {"design": answer["by_design"] == "yes", "never": answer["happens"] == "no",
                                   "nit": answer["severity"] == "nitpick"}.items() if hit}
    return fits or {"fix"}


def calibration(marks, claims, judged):
    """How the judge did against the marks: a line for each, the matches, the swaps, and whether it passes."""
    if set(marks) != {c["mark"] for c in claims} or not set(marks.values()) <= set(PICKS):
        sys.exit("marks.json and marked-claims.json do not hold the same marks")
    lines, hits, swaps = [], 0, 0
    decided = {mark: pick for mark, pick in marks.items() if pick != "unsure"}
    for mark, pick in decided.items():
        given = [picks(judged[c["id"]]["final"]) for c in claims if c["mark"] == mark]
        hit = all(pick in fits for fits in given)
        swap = any((pick == "fix" and fits == {"wrong"}) or (pick == "wrong" and fits == {"fix"}) for fits in given)
        hits, swaps = hits + hit, swaps + swap
        lines.append((mark, pick, ["/".join(sorted(fits)) or "cannot tell" for fits in given], "match" if hit else "SWAP" if swap else "miss"))
    needed = MARKS_NEEDED.get(len(decided))
    return lines, hits, swaps, needed, needed is not None and hits >= needed and not swaps


def calibrate():
    marks = json.loads((HERE / "marks.json").read_text())["marks"]
    lines, hits, swaps, needed, passed = calibration(marks, load("marked", "claims"), load("marked", "judged"))
    for mark, pick, given, result in lines:
        print(f"{mark:>3}  owner {pick:<7} judge {', '.join(given):<28} {result}")
    bar = f"{needed} needed" if needed else "too few marks to test the judge"
    print(f"{hits} of {len(lines)} marks match, {bar}; {swaps} swapped between wrong and worth fixing: {'PASS' if passed else 'FAIL'}")
    agreement_lines(load("marked", "judged"))
    cost_line("marked")


# Matching

def known(case_id):
    return review_eval.load_cases()[case_id]["bugs"]


def match(name):
    claims, judged = load(name, "claims"), load(name, "judged")
    by_case = {}
    for claim in claims:
        by_case.setdefault(claim["case"], []).append(claim)

    def one(who, case, part):
        ids, items = [c["id"] for c in part], known(case)

        def check(row):
            same = row.get("same_as")
            lists = [row.get("items"), row.get("other_file")]
            return (all(isinstance(some, list) and all(isinstance(i, str) and i in items for i in some) for some in lists)
                    and not set(lists[0]) & set(lists[1]) and (same is None or same in ids and ids.index(same) < ids.index(row["id"])))
        sheet = "# Known problems\n\n" + "".join(f"{i} | {text}\n" for i, text in items.items()) + "\n# Claims\n\n" + "".join(f"{c['id']} | {c['claim']}\n" for c in part)
        return ask(name, case, who, "match.md", sheet, ids, check)

    first = together([lambda case=case, part=part, who=who: one(who, case, part) for case, part in by_case.items() for who in ("match-a", "match-b")])
    a, b = ({k: v for part in half for k, v in part.items()} for half in (first[::2], first[1::2]))
    differ = {c["case"] for c in claims if any(set(a[c["id"]][part]) != set(b[c["id"]][part]) for part in ("items", "other_file")) or a[c["id"]]["same_as"] != b[c["id"]]["same_as"]}
    third = {k: v for part in together([lambda case=case: one("match-c", case, by_case[case]) for case in by_case if case in differ]) for k, v in part.items()}
    matched = {}
    for claim in claims:
        i = claim["id"]
        votes = [row[i] for row in (a, b, third) if i in row]
        same = collections.Counter(v["same_as"] for v in votes).most_common(1)[0]
        matched[i] = {"a": sorted(set(a[i]["items"])), "b": sorted(set(b[i]["items"])),
                      "items": sorted(x for x, n in collections.Counter(x for v in votes for x in set(v["items"])).items() if n > 1),
                      "other_file": sorted(x for x, n in collections.Counter(x for v in votes for x in set(v["other_file"])).items() if n > 1),
                      "same_as": same[0] if same[1] > 1 else None}
    again = [c for some in repeats(claims, matched).values() if len({group(judged[c["id"]]["final"]) for c in some}) > 1 for c in some]
    if again:  # the same failure must get the same answers: judge its claims again, side by side
        judged.update(judge_claims(name, again, turn="-again"))
        save(name, "judged", judged)
    save(name, "matched", matched)
    print(f"{name}: matched, {len(again)} claims judged again because repeats had different answers")


def repeats(claims, matched):
    """Claims by the first one that describes the same failure."""
    def first(i):
        while matched[i]["same_as"]:
            i = matched[i]["same_as"]
        return i
    found = {}
    for claim in claims:
        found.setdefault(first(claim["id"]), []).append(claim)
    return found


# Scores

def share(part, whole):
    return f"{part} of {whole} ({100 * part / whole:.0f}%)" if whole else "nothing to count"


def agreement(judged):
    """For each question: how often two judges gave the same answer, and how often on its rare answer. Questions after "true" count only where both said yes."""
    found = {}
    for q in ("true", *QUESTIONS):
        pairs = [(j["a"][q], j["b"][q]) for j in judged.values() if q in ("true", "area") or j["a"]["true"] == j["b"]["true"] == "yes"]
        rare = [pair for pair in pairs if RARE.get(q) in pair]
        found[q] = (sum(a == b for a, b in pairs), len(pairs), sum(a == b for a, b in rare), len(rare))
    return found


def agreement_lines(judged):
    trusted = True
    for q, (same, pairs, rare_same, rare) in agreement(judged).items():
        needed = 95 if q == "true" else 85
        enough = not pairs or 100 * same >= needed * pairs
        trusted = trusted and enough
        extra = f"; on '{RARE[q]}' alone {share(rare_same, rare)}" if q in RARE else ""
        print(f"agreement on {q}: {share(same, pairs)}, {needed}% needed{extra}{'' if enough else '  NOT TRUSTED'}")
    return trusted


def tally(claims, judged):
    """How many claims are in each group, and the lowest and highest count of false ones."""
    counts = collections.Counter(group(judged[c["id"]]["final"]) for c in claims)
    low = sum(counts[g] for g in FALSE)
    return counts, low, low + counts["cannot tell"]


def score(name):
    claims, judged, matched, reviews = (load(name, part) for part in ("claims", "judged", "matched", "reviews"))
    cases, by_id = review_eval.load_cases(), {c["id"]: c for c in claims}
    for reviewer in sorted({r.rsplit("-run", 1)[1] for r in reviews}, key=int):
        own = [r for r in reviews if r.endswith(f"-run{reviewer}")]
        mine = {}  # a claim repeated within one review counts once
        for first, some in repeats(claims, matched).items():
            for claim in some:
                if claim["review"] in own:
                    mine.setdefault((claim["review"], first), claim)
        unique = list(mine.values())
        print(f"\n# run{reviewer}: {len(own)} reviews, {len(unique)} claims")
        for label, some in (("all claims", unique), ("without missing test cases", [c for c in unique if not c["gap"]])):
            counts, low, high = tally(some, judged)
            print(f"{label}: " + ", ".join(f"{g} {counts[g]}" for g in GROUPS))
            print(f"  false: {share(low, len(some))}" + (f" to {share(high, len(some))}" if high != low else "") + f", target under 10%: {'met' if some and high * 10 < len(some) else 'not met'}")
        print(f"nitpicks: {tally(unique, judged)[0]['nitpick'] / len(own):.1f} for each review")
        fixing = [c for c in claims if c["review"] in own and group(judged[c["id"]]["final"]) == "worth fixing"]
        caught = {(c["case"], item) for c in fixing for item in matched[c["id"]]["items"]}
        all_known = {(r.rsplit("-run", 1)[0], item) for r in own for item in known(r.rsplit("-run", 1)[0])}
        serious = {(case, item) for case, item in all_known if item in cases[case]["serious"]}
        print(f"known bugs caught: at most {share(len(caught), len(all_known))}, serious ones at most {share(len(caught & serious), len(serious))}")
        for area in QUESTIONS["area"]:
            print(f"  worth fixing in {area}: {sum(1 for c in unique if c in fixing and judged[c['id']]['final']['area'] == area)}")
    print()
    trusted = agreement_lines(judged)
    pairs = {(i, item) for i, m in matched.items() for item in (*m["a"], *m["b"])}
    same = sum(item in matched[i]["a"] and item in matched[i]["b"] for i, item in pairs)
    enough = not pairs or 100 * same >= 85 * len(pairs)
    print(f"agreement on matches: {share(same, len(pairs))}, 85% needed{'' if enough else '  NOT TRUSTED'}")
    for i, m in matched.items():
        if m["items"] and (held := group(judged[i]["final"])) != "worth fixing":
            print(f"settle by hand: {i} ({by_id[i]['review']}) is '{held}' but describes {', '.join(m['items'])}")
        if m.get("other_file"):
            print(f"right failure, wrong file, not counted as caught: {i} ({by_id[i]['review']}) describes {', '.join(m['other_file'])}")
    print("only bugs have a list of what should be found; plan, standards and tests need one before a share caught can be given")
    print(f"scores: {'trusted as far as the judges agree; run calibrate for the marks' if trusted and enough else 'NOT TRUSTED'}")
    cost_line(name)


def cost_line(name):
    logs = [log for out in (review_eval.WORK / "runs").glob(f"judge-{name}-*") for log in out.glob("*.jsonl")]
    used = [review_eval.cost(log) for log in logs]
    print(f"cost: {sum(u or 0 for u in used):.1f} units in {len(logs)} sessions" + (f", {used.count(None)} without a figure" if None in used else ""))


if __name__ == "__main__":
    {"marked": marked, "split": split, "judge": judge, "calibrate": calibrate, "match": match, "score": score}[sys.argv[1]](*sys.argv[2:])
