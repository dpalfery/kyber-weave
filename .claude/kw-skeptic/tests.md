Your part is the tests. Look up which tests reach each changed method with `code_show_impact_of_changing_symbol`, at `depth` 3 and `charBudget` 20000. An answer can still be cut short, so search the tests for the name too before you say that nothing reaches it. Report each changed branch, limit or failure that no test would catch if it were wrong, and each changed test that would pass anyway.

Try to fool each new check: change the order of the input, leave a part out, or give it the wrong shape. It must fail, and say which file is wrong.
