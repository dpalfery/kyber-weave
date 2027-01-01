Your part is the tests. Look up which tests reach each changed method with `code_show_impact_of_changing_symbol`. Report each changed branch, limit or failure that no test would catch if it were wrong, and each changed test that would pass anyway.

Try to fool each new check: change the order of the input, leave a part out, or give it the wrong shape. It must fail, and say which file is wrong.
