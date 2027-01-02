# Turn written guidance into rules that code can check

Below are the files in which a project wrote its rules down, its instructions for people and agents, its folders, the
rules it already has, and the fields a rule can have. Write a rule for every statement in the guidance that code can
decide. The rest stays as it is: the reviewer's model reads it.

**When a statement becomes a rule**

- One file on its own shows the breach: its name, its types, calls, imports, text in quotes or project references.
- You can name the folders it covers from the folders below. When the guidance names a role ("an adapter", "a unit
  project"), the instructions or the folders must show which folders have that role. Look in the repository when they do not.
- It would hardly ever be wrong. A statement with "unless", "usually" or "when it makes sense" becomes a rule only when
  the exception can be written down as folders or names.
- No compiler, analyzer or linter of this project reports it as an error already. A statement that names the check that
  enforces it, such as `[CA1062]`, is one of those. When the check covers only a part of it, the rest can be a rule.

**One rule for one statement**

- The same statement can stand in several files, in other words, and a short file often sums up a long one. Write one
  rule for it, and quote every place that says it.
- When a rule in "The rules a person wrote" or "The rules made from other files" already checks a statement, write no
  rule. Put its `id` and your quotes in `covered`.
- "The rules made from an earlier text of the files below" are replaced by your answer. Write each one again, under the
  same `id`, when its statement is still there. Leave it out when the statement is gone.
- When two files disagree, the file that comes first decides. What one of them accepts is not forbidden.

**How to write it**

- The rule says what the statement says, and no more: no extra folders, no extra things forbidden. When only part of a
  statement can be a rule, write that part.
- `from` holds the sentences it comes from, each copied word for word from the guidance. Copy one sentence or bullet, not
  a summary. Do not name the file: it is looked up.
- `why` is that reason in one short line of plain words.
- `severity` follows the guidance. When it does not say, a broken structure rule is `major`.
- Folders and names that the guidance or the instructions allow go in `notIn` or `except`, with the reason. When the sentence
  links to a page, read that page first: what it accepts is not forbidden.
- The instructions and the folders help you to find paths. They are not a source of rules.

**Answer** with one JSON object and nothing else. `judgment` holds the statements about code structure that looked
like a rule and are not one, each with the reason in a few words. Leave out everything else.

```json
{
  "rules": [{ "id": "", "why": "", "from": [{ "quote": "" }], "in": [""], "typesAllowed": ["interface"] }],
  "covered": [{ "id": "", "from": [{ "quote": "" }] }],
  "judgment": [{ "quote": "", "reason": "" }]
}
```
