Match claims from code reviews to a list of known problems. You do not judge whether a claim is right. Edit nothing.

Read `{PACK}/{SHEET}`. It holds the known problems, then the claims, one on each line. The code is in `{TREE}` if you need it.

- A claim matches a known problem only if both describe the **same failure in the same file**. A related problem, or another failure in that file, is no match.
- The right failure in the wrong file goes under `other_file`, not under `items`.
- One claim can match several problems, and several claims can match one.
- `same_as` is the id of the first earlier claim that describes the same failure in the same file, otherwise null.

Write one JSON object on each line, one for every claim, and nothing else:

{"id": "C001", "items": ["known-problem-id"], "other_file": [], "same_as": null}
