# The fields of a rule

```json
{
  "rules": [
    {
      "id": "contracts-hold-interfaces",
      "why": "A contracts project holds only interfaces",
      "in": ["src/Shop.Contracts/**"],
      "typesAllowed": ["interface"],
      "except": [{ "name": "OrderId", "why": "Shared with the client library" }]
    }
  ]
}
```

Every rule needs `id`, `why`, `in` and at least one check. An unknown or misspelled field refuses the whole file.

| Field | What it says |
|---|---|
| `id` | A short name in lower case with hyphens. |
| `why` | The reason, in one line without a full stop. It is shown with every breach. |
| `in` | The files it covers, as globs from the repository root: `src/Shop.Contracts/**`, `**/*.cs`. |
| `notIn` | Files inside `in` that it leaves out. |
| `severity` | `critical`, `major` (the default), `minor` or `nitpick`. A broken layer rule is `major`. |
| `except` | Accepted breaches, each with a `name` and a `why`. |

The checks. A rule can have more than one:

| Check | A breach is | Example |
|---|---|---|
| `fileNamesForbidden` | a file whose name matches the pattern | `"Tests?\\.cs$"` |
| `typesAllowed` | a declared type of any other kind | `["interface"]` |
| `typeNamesForbidden` | a declared type whose name matches the pattern | `"Tests?$"` |
| `modifiersForbidden` | a declared type with that modifier | `["sealed"]` |
| `usesForbidden` | a use of that member, of any member, of a member of anything, or a new object | `["DateTime.UtcNow", "File.*", "*.unwrap", "new Random"]` |
| `importsForbidden` | an import of that namespace or module, or of one below it | `["Npgsql"]` |
| `textForbidden` | a text in quotes that matches the pattern | `"(?i)^select "` |
| `referencesForbidden` | a project file that references that project or package | `["Shop.Data"]` |
| `referencesAllowed` | a project file that references any other project | `["Shop.Domain"]` |
| `optionalServicesForbidden` | a constructor that lets the caller leave out an injected service | `true` |

- `publicOnly: true` limits the type checks of a rule to public types.
- C# is read with its own parser. Swift, TypeScript, JavaScript, React and Rust are read through the code index, so a repository with those needs one: `codegraph init`, then `codegraph sync` after a change. A file the index has not seen as it is now is reported as not checked.
- What the index does not hold cannot be found: a Rust macro such as `panic!`, and a member that is read but not called, such as `process.env.KEY`. Optional services are seen only in C#.
- In a long chain such as `a.b.c()` the index can keep only `c`. Write `*.c` to find it in every form.
- Write a use as that language does: `new Date` in TypeScript, `Date` in Swift, `std::fs::read` in Rust. An import of a file of the repository is found by its path as well: `web/data` covers `import "../data/store"`.
- The tests inside a Rust file, after `#[cfg(test)]`, are left out.
- Kinds of type: `interface`, `class`, `record`, `struct`, `enum`, `delegate`, `protocol`, `actor`, `extension`, `trait`, `type`.
- Name a member the way the code writes it, without its namespace: `File.Exists`, not `System.IO.File.Exists`.
- Patterns are .NET regular expressions. Looking ahead, looking behind and back-references are not available.
- Comments never count as code, and `nameof(...)` is not a use.
- A rule that code in a file's own text cannot decide does not belong here.
