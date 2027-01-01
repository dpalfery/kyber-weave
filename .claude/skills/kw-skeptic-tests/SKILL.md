---
name: kw-skeptic-tests
description: "What the kw-skeptic-reviewer agent checks when its part is the tests. Only for that agent; do not use it by itself."
---

How to work and how to report is in the `kw-skeptic-reviewer` agent. This is what to check.

Your part is the tests. Look up which tests reach each changed method with `code_show_impact_of_changing_symbol`. Report each changed branch, limit or failure that no test would catch if it were wrong, and each changed test that would pass anyway.

Try to fool each new check: change the order of the input, leave a part out, or give it the wrong shape. It must fail, and say which file is wrong.
