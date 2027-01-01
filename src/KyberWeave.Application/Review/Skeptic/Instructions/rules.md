# Turn review guidance into rules that code can check

Below are a project's review guidance, its instructions for people and agents, its folders, and the fields a rule can
have. Write a rule for every statement in the review guidance that code can decide. Leave out what the project's own rules
already check. The rest stays as it is: the reviewer's model reads the guidance itself.

**When a statement becomes a rule**

- One file on its own shows the breach: its name, its types, calls, imports, text in quotes or project references.
- You can name the folders it covers from the folders below. When the guidance names a role ("an adapter", "a unit
  project"), the instructions or the folders must show which folders have that role. Look in the repository when they do not.
- It would hardly ever be wrong. A statement with "unless", "usually" or "when it makes sense" becomes a rule only when
  the exception can be written down as folders or names.

**How to write it**

- The rule says what the statement says, and no more: no extra folders, no extra things forbidden. When only part of a
  statement can be a rule, write that part.
- `quote` is the sentence it comes from, copied word for word from the review guidance. Copy one sentence or bullet, not a summary.
- `why` is that reason in one short line of plain words.
- `severity` follows the guidance. When it does not say, a broken structure rule is `major`.
- Folders and names that the guidance or the instructions allow go in `notIn` or `except`, with the reason. When the sentence
  links to a page, read that page first: what it accepts is not forbidden.
- The instructions and the folders help you to find paths. They are not a source of rules.

**Answer** with one JSON object and nothing else. `judgment` holds the statements about code structure that looked
like a rule and are not one, each with the reason in a few words. Leave out everything else.

```json
{
  "rules": [{ "id": "", "why": "", "quote": "", "in": [""], "typesAllowed": ["interface"] }],
  "judgment": [{ "quote": "", "reason": "" }]
}
```
