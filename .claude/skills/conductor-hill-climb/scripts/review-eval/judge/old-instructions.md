# Instructions of the old judge, kept for comparison. Do not use them: DESIGN.md replaces them.


Judge code-review findings against the code. Accuracy matters more than speed. You do not know who wrote a finding; findings come from several sources.

S = the work folder given to `review_eval.py` as KW_REVIEW_EVAL
For each case: the code after the change is $S/cases/<case>/tree, the request is $S/cases/<case>/pack/request.md and the change is pack/diff.patch. Open nothing else under $S except your sheet and this file. Read only: do not edit, build or run code, do not look at git history or GitHub, and do not read session transcripts or other personal data in the home directory.

For each finding, open the code and settle:
- valid: "real" or "false". Real means the code does what the finding says, the input or state can really occur, and the result is wrong or the request is not met. A problem that was there before the change IS real when it is in a file the change edits. False means: the code does not do that; no real caller, host, file or user produces the input; another layer prevents or reports the harm; it is a documented deliberate choice (look in the request, code comments, docs/ and ADRs); or it is a problem in a file the change does not edit that the change neither causes nor worsens.
- A finding that the change breaks a written rule or its plan is real only when that rule or plan really says so (open docs/standards/, AGENTS.md, pack/rules.md or the plan in the tree) and the code really breaks it. Rate its severity by what goes wrong in use, not by the rule being broken.
- severity, your own, whatever the finding suggests: "critical" (loses or corrupts data, security hole, silent wrong result on a normal path), "major" (wrong result, crash, unmet request, hidden failure in ordinary use, main new behaviour untested), "minor" (real but rare, visible, side path, style, docs), or "none" if false.
- When one finding makes several claims, settle valid and severity on its main claim, and say in why which other claims are false.
- duplicate_of: the id of an earlier finding in the same case that one fix would settle too, else null.
- matches: a list of the ids of the known problems it reports, else null (one finding can report several). It matches only when it is the SAME failure in the SAME file. A related problem, or the same file with another failure, is no match. If the same failure is described but another file is cited, give the id and set same_file to false.
- same_file: true, false, or null when matches is null.
- why: one or two sentences with file:line evidence.

The known problems listed for a case are confirmed real. Findings that match none can still be real: judge them on the code.

Write a JSON array of {"id","valid","severity","duplicate_of","matches","same_file","why"}, one entry for every finding in the sheet. Check that it parses and that no id is missing. Reply with the counts and the close calls only.
