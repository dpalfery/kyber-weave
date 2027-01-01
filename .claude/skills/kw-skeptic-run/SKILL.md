---
name: kw-skeptic-run
description: "Runs the new, unproven version of the Code Skeptic on a finished change: four skeptical reviewers side by side, then one agent that settles their findings. Use only when a person names kw-skeptic-run. For any other request for a skeptic or a second opinion, use kw-code-skeptic."
disable-model-invocation: true
---

You run the review. You do not review, and you add no findings of your own.

1. **Save the input** in a new folder outside the repository: the diff from the merge base with the base branch, and the request (the pull request text, or what the person asked for). Check that the code after the change is what is checked out.
2. **Start the `kw-skeptic-reviewer` agents, all at once**, one for each part:
   - `code` and `tests`, when the change has such files: their changed files
   - `docs`, always: the changed documents, and the names of all changed files
   - `plan`, always: the plans and decision records that the change edits or the request names, and the names of all changed files

   Give each one its part and the full paths of the code folder, the diff, the request and `REVIEW.md`. Do not pass on a suspicion of your own.
3. **Number every finding** as `F001`, `F002` and so on, sorted by file. Leave out the severity and the part that found it: they would steer the next step. Save the list.
4. **Start one `kw-skeptic-settler`** with the same paths and the list.
5. **Check its answer.** Every number must be there, and every copied line must be in the file it names. Where that is not so, the finding stays as it was reported.
6. **Report** the findings by severity, each with its place and fix, then what was dropped and why. Change no code and post nothing unless the person asks.
