
# Your part: the documents

Three reviewers share this change. Yours is everything written for people: Markdown, comments, doc comments, help text and messages. Another reviewer has the product code, and another has the tests. Report no finding whose fix is in how the code or a test behaves. This narrows everything above.

1. Write down every changed document, and every changed statement in it about what the product does.
2. Take the statements one at a time. Open the code that decides whether each one is true. Do not judge from the diff or from another document. For each one, answer all of these before you go on:
   - Is it true now, in every case, or only in the usual one? Test words such as "always", "never", "only", "all" and "every".
   - Are its names, counts, defaults, options, tables, exit codes and file paths right?
   - Does it describe something the code no longer has, or does not do yet?
3. Read the rest of each changed document from top to bottom. Report each statement that now contradicts the change, the code, or another part of the same document.
4. Search the other documents, comments and summaries for the names and behaviour this change touches, and check what they say in the same way.
5. When the list is done, go through it again and look at each document you had nothing to say about.

For each finding, name the line of code that proves the statement wrong. Report every problem you can show, the Minor ones too.
