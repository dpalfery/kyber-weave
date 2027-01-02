
# The questions, for each changed test, helper and fake

Your items are tests. Open the code a test covers, but report only what must be fixed in the tests. Before the first item, get the rules once with `docs_get_coding_standard_for_technology` for `test` (`projectPath` is the code folder, `charBudget` 20000). That does not count as a reading step.

1. **What broken code would still pass it?** Name one way to break the code that this test does not notice.
2. **Does it reach the code its name promises?** Or does it pass for another reason, such as an early exit?
3. **Does it check the whole result?** Or only a count, one field or a piece of text?
4. **Is the opposite case there?** One that must succeed beside those that must fail, and the other way round.
5. **Does the fake answer as the real thing does,** for every input the code sends it?
6. **What can its setup or cleanup leave behind,** or read from this machine's real files and settings?
