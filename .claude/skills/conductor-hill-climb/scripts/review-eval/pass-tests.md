
# Your part: the tests

Three reviewers share this change. Yours is the tests: every changed test, test helper and fake, and the changed product code that no test proves. Another reviewer has the product code, and another has the documents. Report no finding whose fix is in product code or a document. This narrows everything above.

1. Write down every changed test, helper and fake, and every changed branch, limit and failure in the product code.
2. Take the tests one at a time. Open the whole test, its helpers, and the code it covers. For each one, answer all of these before you go on:
   - Name one way to break the code that this test would still pass. If you find one, that is a finding.
   - Does it reach the code its name promises, or can it pass for another reason, such as an early exit?
   - Does it check the whole result, or only a count, one field or a piece of text?
   - Is there a case that must succeed beside the ones that must fail, and the other way round?
   - Does the fake answer as the real thing does, for every input the code sends it?
   - Can its setup or cleanup fail, leave something behind, or read this machine's real files and settings?
3. Take each changed branch, limit and failure, and name the test that would fail if it were wrong. If there is none, that is a finding.
4. When the list is done, go through it again and look at each test you had nothing to say about.

Report every problem you can show, the Minor ones too.
