---
name: kw-review-rules
description: "Writes or changes a project's own structure rules for code review, which are checked without a model. Use when asked to add a review rule, to allow an exception to one, or to enforce a layer, a folder, a naming or a forbidden-call rule. Do NOT use to review a change or to write a coding standard."
license: MIT
metadata:
  author: dpalfery
  version: 0.1.0
---

# Writing structure rules for a project

A project keeps its structure rules in `.kyber-weave/review-rules.json`. `kyber-weave review rules` checks every
change against them in a few seconds and without a model. A rule says which files it covers and what they may not do.

## Do this

1. **Put the rule in one sentence**: which files, what they may not do, and why. Ask only for what the request and the
   code do not tell you.
2. **Check that code can decide it.** It can when the answer is in one file's name, types, calls, imports, text or
   references. If it needs an opinion ("keep it simple"), say so and put the sentence in `REVIEW.md` instead: the
   reviewer's model reads that file.
3. **Write the rule** with the fields in [references/rule-fields.md](references/rule-fields.md). Look first whether a
   rule in the file already covers it, and widen that one.
4. **Run it on everything that is there today**:

   ```bash
   kyber-weave review rules . --all
   ```

   Read the breaches. A place that is right and still listed means that the rule is too wide: narrow it. No breach at
   all proves nothing yet, so go on with step 5.
5. **Prove that it finds a mistake.** Make one on purpose in a scratch file inside the folders it covers, run
   `kyber-weave review rules .`, see it reported, and delete the scratch file.
6. **Report** the rule, how many places break it today, and the exceptions you propose.

## Exceptions

- An exception names one thing and says why: `{ "name": "LegacyStore", "why": "Moves to Data in issue 12" }`. The name
  is the one the breach is reported with, or the path of the file.
- **A person decides on an exception.** Propose it with its reason. Do not add one to make a run pass.
- Old breaches need no exception. A change is only blamed for what it adds.

## Rules that come from REVIEW.md

`.kyber-weave/review-rules.generated.json` is made from `REVIEW.md` whenever that file changes. Do not edit it. To
change such a rule, change its sentence in `REVIEW.md`, or write a rule with the same `id` in `review-rules.json`: the
one a person wrote wins.
