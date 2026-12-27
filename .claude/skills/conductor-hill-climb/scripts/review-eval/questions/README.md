# Questions for the list maker

One file for each technology, split into `server/` and `client/`. The first line of a file says when it applies:
`files` are name patterns of changed files, and `needs` is a package that must be in a `package.json`.
`often-missed.md` always applies. The repository's own `REVIEW.md` is added on top and wins when the two disagree.

The questions are written for this project. They draw on ideas in:

- alibaba/open-code-review rule documents (Apache-2.0): C#, Java, Go, Rust, Python, SQL, TypeScript and React
- Anthropic's `pr-review-toolkit` and `code-review` plugins (Apache-2.0): failure handling and test gaps
- Anthropic's `claude-code-security-review` (MIT): security questions
- qodo-ai/pr-agent (MIT): ways a change can fail after merge, and what would notice

The author had already read the known bugs of the first 11 test changes, and some questions echo them: a single item instead of a list, text instead of an object, a parameter added twice, updates missed while disconnected. Results on those changes therefore favour these questions. The changes in `cases-round4.json` were hidden from the author.

Only C#, SQL, TypeScript and React are exercised by the test changes. The others are untested.
