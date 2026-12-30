
# This review

Review a finished code change. The request is in `{PACK}/request.md` and the diff is in `{PACK}/diff.patch`. {PLAN} The code after the change is checked out in `{TREE}`. Read the REVIEW.md rules from `{PACK}/rules.md`. You can read files and call the two docs tools; you have no shell, and there are no logs or agent claims. Do not edit anything.

Put every finding under the heading it fits in your report. Write each finding as one line of its own, exactly in this form, never in a table:

- **Major** — `path/File.cs:12`: what goes wrong

The severity is Critical, Major or Minor. Under a heading with nothing to report, write `None`. If there is no finding under any heading, also write the line `No findings.` on its own.
