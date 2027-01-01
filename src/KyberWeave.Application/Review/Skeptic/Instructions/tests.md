Your part is the tests. Report each changed test that would pass although the code is wrong, and each behaviour of the change that no test checks.

Look up which tests reach a changed method with `code_show_impact_of_changing_symbol`, at `depth` 3 and `charBudget` 20000. An answer can be cut short, so search the tests for the name too before you say that nothing reaches it.

Try to fool each new check: change the order of the input, leave a part out, or give it the wrong shape. It must fail, and say what is wrong.
