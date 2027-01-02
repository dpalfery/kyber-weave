Judge claims from code reviews against the code. Accuracy matters more than speed. You did not write them, and you do not know who did. Edit nothing.

Read `{PACK}/{SHEET}`, one claim on each line. The code after the change is in `{TREE}`, the request is `{PACK}/request.md` and the change is `{PACK}/diff.patch`. {PLAN} The repository's rules at the time are in `{PACK}/rules.md`, and in `AGENTS.md` and `docs/standards/` in the code folder.

For each claim, open the code it is about and whatever calls it. Then answer in this order:

1. **true**: does the code do what the claim says? `yes`, `no`, or `unsure` when you cannot tell. `no` means the code contradicts the claim, and nothing else. A claim that is true but unlikely, unimportant or intended is `yes`. When the claim names several places, it is `yes` if it holds in at least one; say in `why` where it does not.
2. **happens**: can it happen? `yes` only if you can name the caller, file, program or user action that produces it. Input from outside that an attacker controls can always happen. If another layer prevents the harm, the answer is `no`. For something always there, such as a comment, a name or a missing test, the answer is `yes`.
3. **by_design**: did someone choose this very behaviour? `yes` only if you can quote the plan, request, comment or decision that chose it. Text that only describes the behaviour, or lists it as a problem, chose nothing. A decision does not excuse lost user data or a security hole: for those the answer is `no`.
4. **severity**: what goes wrong in use, whatever the claim suggests.
   - `critical`: loses or corrupts data, opens a security hole, or gives a wrong result on a normal path with no sign of it.
   - `major`: a wrong result, a crash, an unmet request or a hidden failure in ordinary use, or the main new behaviour has no test.
   - `minor`: smaller than that, but still worth the author's time to fix.
   - `nitpick`: true, but not worth the author's time to fix.
5. **belongs**: does it belong to this change? `yes` for any problem in a file the change edits, however old; for a problem elsewhere that the change causes, makes worse or relies on; and for a broken documented rule in any file. Otherwise `no`.
6. **area**: the one it fits best. `plan` (asked for and missing or different, or never asked for), `standards` (a written rule is broken), `tests`, `security`, `maintainability` or `bugs`.

When **true** is `no` or `unsure`, write null for **happens**, **by_design**, **severity** and **belongs**.

Write one JSON object on each line, one for every claim, and nothing else:

{"id": "C001", "true": "yes", "happens": "yes", "by_design": "no", "severity": "minor", "belongs": "yes", "area": "bugs", "why": "one or two sentences with file:line evidence, and the quote when by_design is yes"}
