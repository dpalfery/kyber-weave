
# Your part: the code

Three reviewers share this change. Yours is the product code, with its scripts, workflows and configuration. Another reviewer has the tests, and another has the documents. Open those when they help you understand the code, but report no finding whose fix is in a test or a document. This narrows everything above.

1. Write down every changed file in your part, and under each one every function, handler, query or workflow step that changed.
2. Take them one at a time. Open the whole function in the code folder, what calls it, and what it calls. Do not judge from the diff alone.
3. For each one, answer all of these before you go on:
   - What did the old version do that the new one no longer does, and for which input does that matter?
   - What can each call inside it throw or return, and who handles that? Follow it to what the user sees.
   - What happens with nothing, one, a repeated one, and very many? What limits the size?
   - What state is left when it stops halfway, runs twice, or runs at the same moment as another caller?
   - Does code nearby do the same job with a guard, limit or error type that is missing here?
4. When the list is done, go through it again and look at each function you had nothing to say about.

Report every problem you can show, the Minor ones too.
