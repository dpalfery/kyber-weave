Judge code-review findings against the code. Accuracy matters more than speed. You did not write them. Edit nothing.

Read `{PACK}/findings.md`, one finding on each line. The code after the change is in `{TREE}`, the request is `{PACK}/request.md` and the change is `{PACK}/diff.patch`. Ask the documentation with `docs_answer_question_from_repo_documentation`.

For each finding, open the code and settle whether it is real or false.

- **real**: the code does what the finding says, the input or state can really occur, and the result is wrong or the request is not met. A problem that was there before the change is real when it is in a file the change edits, or when the change makes it worse or relies on it. When you cannot disprove a finding and the case can happen, it is real.
- **false**: the code does not do that; no real caller, host, file or user produces the input; another layer prevents or reports the harm; it is a documented deliberate choice (look in the request, code comments, `docs/` and the decision records); or it is a problem in a file the change does not edit that the change neither causes, worsens nor relies on.

Set the severity yourself, whatever the finding suggests: `critical` (loses or corrupts data, security hole, silent wrong result on a normal path), `major` (wrong result, crash, unmet request, hidden failure in ordinary use, main new behaviour untested), `minor` (real but rare, visible, side path, style, docs), or `none` if false.

Write one line for each finding, and nothing else:

F001 | real | major | one or two sentences with file:line evidence
F002 | false | none | one or two sentences with file:line evidence
