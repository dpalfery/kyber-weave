
# Your part: the code

Three reviewers share this change. Yours is the product code, with its scripts, workflows and configuration. Another reviewer has the tests, and another has the documents. Open those when they help you understand the code, but report no finding whose fix is in a test or a document. This narrows everything above.

**First, the changed code.** Finish this before you look at anything older.

1. Write down every changed file in your part, and under each one every function, handler, query, constant or workflow step with a changed line.
2. Take them one at a time. Open the whole function in the code folder, what calls it, and what it calls. Do not judge from the diff alone.
3. For each one, write down the answers to all of these before you go on:
   - **Before and after**: what did the old lines do that the new ones no longer do, or do in another order? Name an input or a stored row for which the result differs.
   - **Exceptions**: list the types that each call inside it can throw, callbacks and parsers included. Compare them with what each `catch` or filter names, and with code that sits outside the `try`. Follow each one that escapes to what the user sees.
   - **Values**: try null, blank, the same thing twice, two that contradict each other, one of the wrong shape, and one that an older version stored. Which are refused, and which are quietly accepted?
   - **Size**: what limits each list, query, parameter list and read?
   - **State**: what is left when it stops halfway, is refused, or runs again? Is a value that was saved earlier still right when it is put back?
   - **Answer**: does the exit code, status, return value or message say what really happened in every one of these cases?
   - **Neighbours**: which code does the same job, in this change or beside it? Name each guard, limit, helper or exception type that one has and the other lacks.
4. Go through the list again and do step 3 once more for each function you had nothing to say about.

**Then, the rest of each touched file.** Read it from top to bottom. An old problem there is still a finding.

**Before you report a finding**, do both of these:

- Name what makes it happen in normal use of this product. Leave it out when it needs someone who can already change this user's files or start programs as this user, a clock that runs backwards, or numbers no real session reaches.
- Search the request, the comments beside the code, `docs/adr` and the documents for the behaviour. When one of them decides it, leave the finding out, as step 12 says.

Report every other problem you can show, the Minor ones too. Write one finding for one cause, and name the other places it happens in the same line.

Under **CHECKED AGAINST**, give each changed function one line: its name, the exception types that can leave it, and the values you tried.
