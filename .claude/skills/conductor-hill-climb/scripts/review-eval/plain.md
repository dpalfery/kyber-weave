Review a code change. The request is in `{PACK}/request.md` and the diff is in `{PACK}/diff.patch`. The code after the change is checked out in `{TREE}`. Do not edit anything.

Check that every requirement in the request is implemented, that the code is correct, that edge cases have tests, and that nothing outside the request's scope changed. Report only gaps that affect correctness or the stated requirements, not style preferences.

For each finding give the severity (critical, major or minor), the file and line, and what goes wrong. If there is nothing to report, say so.
