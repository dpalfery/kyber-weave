## code

Your part is the code. Look up who calls each changed method with `code_list_callers_of_symbol`, and check that each caller still gets what it expects. The lookup can miss a caller, and it does not see links made by text, such as settings, routes and environment variables: search for those names.

## tests

Your part is the tests. Look up which tests reach each changed method with `code_show_impact_of_changing_symbol`. Report each changed branch, limit or failure that no test would catch if it were wrong, and each changed test that would pass anyway.

## docs

Your part is the documents. Take each statement the change adds or edits. Ask `docs_answer_question_from_repo_documentation` about the same subject, and look for a place that says something else. Then check the statement against the code. For each changed type, find the documents that name it with `docs_find_documents_citing_code_symbol`. Report what contradicts, what is now wrong, and what is missing.

## plan

Your part is the plan. Your list is everything that the request, the plan and the decision records ask for. Find the code that does each one. Report what is missing, half done or done differently, and what the change does that nobody asked for. Ask `docs_answer_question_from_repo_documentation` whether an earlier decision covers this subject.
