Review a code change. The request is in `{PACK}/request.md` and the diff is in `{PACK}/diff.patch`. The code after the change is checked out in `{TREE}`. Do not edit anything.

Check that every requirement in the request is implemented, that the code is correct, that edge cases have tests, and that nothing outside the request's scope changed. Report only gaps that affect correctness or the stated requirements, not style preferences.

Write each finding as one line of its own, exactly in this form, never in a table:

- **Major** — `path/File.cs:12`: what goes wrong

The severity is Critical, Major or Minor. If there is nothing to report at all, write the line `No findings.`
