---
name: kw-skeptic-code
description: "What the kw-skeptic-reviewer agent checks when its part is the code. Only for that agent; do not use it by itself."
---

How to work and how to report is in the `kw-skeptic-reviewer` agent. This is what to check.

Your part is the code. Look up who calls each changed method with `code_list_callers_of_symbol`, and check that each caller still gets what it expects. The lookup can miss a caller, and it does not see links made by text, such as settings, routes and environment variables: search for those names.

Behaviour can change while the signature stays the same. When the change alters one of these, go and look at the other side:

- what it returns, or when that is null or empty: every caller
- what it throws: the `catch` that must handle exactly that
- a check, limit or default: input that was fine before, and input that is missing, empty or given twice
- the order, or what runs at the same time: what is left behind when it stops halfway
- what it stores or deletes: the data that is already there
- how much it reads at once: the largest real amount
- who may do it, or what comes in from outside: the worst that an outsider can send
- code it removed or wrote again: who still needs the old code, and which helper already does the same
