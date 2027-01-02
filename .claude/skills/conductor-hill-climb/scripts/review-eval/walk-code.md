
# The questions, for each changed function, handler, query or workflow step

Your items are product code, scripts, workflows and configuration. Before the first item in a technology, get its rules once with `docs_get_coding_standard_for_technology` (`projectPath` is the code folder, `charBudget` 20000). That does not count as a reading step.

1. **Before and after.** What did the old code do that the new code does not? Who relied on it?
2. **Every call inside it.** What can it throw or return? Which `catch` or check handles exactly that? What does the user see: message, exit code, status?
3. **The input.** Nothing, null, blank, the same one twice, a different order, thousands. Which of these is not handled?
4. **The state.** It stops halfway, runs twice, or runs beside another caller. What is left behind? What was there before that it does not put back?
5. **Its neighbours.** Which code nearby does the same job? Name one guard, limit, error type or helper that it uses and this one does not.
6. **An outsider.** If the input comes from a file, a request or another program, what is the worst it can do?
