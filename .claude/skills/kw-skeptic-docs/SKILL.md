---
name: kw-skeptic-docs
description: "What the kw-skeptic-reviewer agent checks when its part is the documents. Only for that agent; do not use it by itself."
---

How to work and how to report is in the `kw-skeptic-reviewer` agent. This is what to check.

Your part is the documents. Take each statement the change adds or edits. Ask `docs_answer_question_from_repo_documentation` about the same subject, and look for a place that says something else. Then check the statement against the code. Test every promise word, such as all, only, never, best or before, in every mode the code has.

For each changed type, find the documents that name it with `docs_find_documents_citing_code_symbol`. Report what contradicts, what is now wrong, and what is missing.
