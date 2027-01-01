# Review guidance

Adds to, never replaces, [`AGENTS.md`](AGENTS.md), [`docs/standards/`](docs/standards/README.md) and [`docs/rules/`](docs/rules/README.md), for the `code-reviewer` council, its lenses and PR bots. Project rules come first; section numbers are ids, not order.

## Ground rules

1. **Every finding names a concrete failure**: input or state, code path, wrong result. "Could be a problem" is not a finding.
2. **Quote the code, verified at that line.**
3. **An edited file is the change's to own**: report every real problem in it, however old or whoever wrote it, graded like any other; "it was there before" and "not my code" never excuse leaving one out or unfixed.
4. **Never report what a gate enforces** (`dotnet format`, compiler, analyzers, `tsc`, ESLint, `clippy`, `docs validate`). A mechanical finding means the author's gate did not run: say so once.
5. **No scope creep**: no unrelated refactors or renames, and no features, abstractions or configurability the task did not ask for. Do flag unrelated edits *in* the diff ([Scope discipline](#scope-discipline)).
6. **Nitpicks** (purely stylistic, no effect on how the application operates: formatting, wording preference, naming style, "I would have written it differently") are not raised or fixed unless `review.policy.fix-level` is `nitpick`; a naming issue that causes a defect or breaks a documented public contract is graded by impact. A comment or document statement that is wrong or misleading, or a document that no longer matches the code, is **major**: never a nitpick or *cosmetic*, even with no runtime effect.
7. **Severity follows consequence**: data loss, wrong figures shown, silent failure or a crash path → critical if it ships silently or corrupts data, else major; wrong only in an edge case with a visible failure → minor; cosmetic → nitpick.

## What not to flag

- Problems in files the change does not edit, unless it worsens or relies on them. A documented rule broken there is still reported, as non-blocking debt in the PR notes (a todo only when a person asks).
- A finding the author answered with a justified reason, unless the reason is demonstrably wrong.

## Recurring defect classes

Check each when the diff touches the pattern.

### 16. Estimated figures in KyberDash data

`dash/` and `docs/dash/` only ([rule](docs/rules/honest-unobservability.md)): KyberDash never estimates what it collects and displays. A value the harness did not report shows as not measured; the fix is capturing the real one. Reject any estimated figure.

- An estimate is any figure neither reported nor exact arithmetic on reported values: a total split across calls or turns (even or weighted), a count from text length (characters ÷ 4), a heuristic floor, an invented band or error bar. Cost computed from published rates is a calculation.
- Only exception: text token counts from the model's published tokenizer (else the closest standard local one), always labelled with the tokenizer and whether it is the model's own. Tokenization never calls an API.

### 15. Seams, file placement and logic in Domain

[Seam rules](AGENTS.md), [test standard](docs/standards/test/test.standards.md). Findings:

- **Resource access outside an adapter or composition root** (`System.IO`, `Process`, `Environment`, `Console`, clock, `Guid.NewGuid`, `Random`, `Mutex`, network): name the seam ([register](docs/reference/seams.md)) and ask for its in-memory test. Also a TypeScript in-memory workaround replacing the real implementation in product code, and an adapter deciding anything beyond translating the call.
- **Logic in `KyberWeave.Domain`** (parsing, validating, rendering, deciding): Domain holds only records, DTOs, property bags, value objects, enums, options and constants, and logic belongs in `KyberWeave.Application`. A read-only property computed from the type's own fields is data.
- **A file in the wrong project or folder** per `AGENTS.md` and the area's `architecture.md`: **major** (override SO-1: the `model-placement` lens on C# files).
- **Anything but an interface in `KyberWeave.Contracts`** (type, constant, method body) is a finding: data goes in `KyberWeave.Domain` (the standard's `Contracts.Models`), code in `Data` or `Application`.
- **A unit-project test reaching a real disk, clock or program** (`test-adequacy`), even when it passes: it spends the 120-second budget and proves nothing the contract suite does not. Use the fake, not a longer timeout.
- **An adapter or sealed framework type added without its register or exceptions entry** (`documentation-accuracy`).

### 1. Absent is not zero (the most frequent class)

[Rule](docs/rules/honest-unobservability.md).

- Missing, unmeasured or unparseable stays distinct from a measured `0`: look for `?? 0`, `|| 0`, `Number(x)`, `Math.max` over empty sets, ternaries merging `null`/`undefined`/`0`.
- An empty filter or array meaning "match nothing" in one place and "match everything" in another: is a defect: state the meaning once and test both.
- Aggregates over partial data (one priced session among unpriced) say they are partial.
- A harness or provider with no telemetry never ranks as efficient.

### 11. Docs, plans, and agent files

- Comments and documentation are in English.
- Documents agree with code *and each other*: status `complete` with open sections, or an archived spec linked from a live README row, is a finding. Relative links resolve after a move or archive.
- Doc comments describe what the code does, not what was hoped ("keys **or** paths" when only paths are returned).
- Agent and prompt files don't contradict themselves (a "cap" beside "no cap"), name the tool or flag they mean, and never tell a non-interactive agent to run an interactive command or confirm an unspecified thing.
- **R16** Agent and skill prompts define every outcome, verdict, key and rubric they use, and change with their sibling contracts. Read prompts literally, never charitably: flag gate deadlock, ambiguity and contradiction or self-contradiction across rules; enforce cross-document and prompt-to-prompt parity.
- Verify a document's claim against the code, not the PR description or another document: every count, size, list, procedure and absolute ("once", "only", "always", "all"), e.g. "~15 files", "creates once", "copies the .git directory". Then search documents the diff did not touch for the old value.
- **R16** Counts, status lines, claimed measurements and links are updated everywhere they appear.
- **R16** *(low evidence)* Skill reference code examples obey the surrounding guidance.
- Ordering comments and sibling paths: §3.
- Edit archived or completed plans only to correct them, never leave them false; open gates (e.g. a live-store acceptance owner gate) are recorded as open, not omitted.

### 10. Tests must prove what they claim

- The assertion matches the test name and PR description; a test that cannot fail for the defect it names is a finding.
- A regression fix ships a test that fails without it.
- Shape-named helpers (`McpWildcardTrio`) match their contents.
- Don't delete a guard assertion while its behaviour is live.
- Test inputs derive from the contract, not the implementation's constants.
- **R14** Structural tests assert structure: scope checks to the job or `needs:` block, compare sets not strings or `IndexOf` order, assert a definition not a mention, derive expected counts from the source, guard JSON `ValueKind` in helpers and `Assert.Fail` with the path. Flag bare single-word `Assert.Contains` matching boilerplate, unguarded `||` assertions where one branch matches unrelated text, and non-contiguous `foreach` field checks over multi-line schemas (require one contiguous assertion of the block).
- **R15** *(low evidence)* On fix PRs, each new guard or parser ships a malformed-input test (wrong type, non-finite, negative, CRLF, empty) that fails with the fix reverted.

### Scope discipline

- A change to `AGENTS.md`, `settings.json`, hooks, CI workflows or generated agent files must be the point of the PR; incidental rewrites (re-wrapped bullets, a block moved outside its markers, a flag dropped from a command the PR does not own) are findings.
- Mixed concerns → `intent-alignment` finding; ask for a split.

### 5. Identity, dedup, and merge correctness

- Merge only on positive identity: differing native IDs are different records; counter-only or time-proximity fusion only when neither record has a native ID.
- Positional matching never overrides explicit identity: identity first, position as fallback, one lookup shared by callers (drawer and detail view).
- Dedup passes cover only sources that can produce twins; `isFileSource` is not evidence of one.
- Merging counters compares *every* dimension, including `reasoning`.
- **R8** A normalisation function exists once: a second copy of a predicate (`normalizeHarnessName`, empty-vs-measured, token-total) is a finding; map keys built with it are looked up with it everywhere. Apply one sanitizer, validator or normaliser per value on every sibling entry path, and derive a field the same way in every module.
- **R9** *(low evidence)* Substring or keyword matching is not identity (`codex-desktop` matching `desktop`, `Contains("documentation waiver")`, `.Contains(retired)`): use equality or an explicit set.
- Watch 0-based vs 1-based endpoints; pagination `page` comes from the *applied* offset and limit.
- *(low evidence)* Check drift against the same root's receipt, not another root's.

### 4. Unbounded work and unbounded growth

- Name what grows and with what input (rows per run, sessions per day, requests per second). Findings: an unpaged (no `LIMIT`) query materialised and JSON-parsed in full where that is unbounded; any per-row query in a loop over all runs or sessions; a structure rebuilt per request that grows with request count or dataset size.
- UI work per render or keystroke: `JSON.stringify` of large payloads, full-tree scans, spreading thousands of items into a constructor (`new X(...ranges)`), O(n²) membership. Large values stringify lazily (on click) behind a size cap.
- Append-only tables (`ingest_log`, caches, quarantine, problem rows) need retention, a read-path index, or a stated reason.
- Dedup and lookup keys never embed the payload (megabytes of prompt in a `Map` key); hash or reference it.
- Time-window clustering says whether it chains (single-linkage, which silently merges distinct events) or is bounded.
- **R7** *(low evidence)* Cap the serialized size of host-supplied payloads and every parser token. Page an external list until `hasNextPage` is false, or fail loudly at the page limit.
- **R17** Judge from the diff, without measuring. An endpoint's store read returns only what its page renders (no C# `Where`/`Skip`/`Take` over a superset); content text (`content_part_text`, tool-call input or result) is selected only by the content view, the section reads (`RequestPromptPreviews`, `SpanPromptText`, `StoredFieldsRows`) and the projection rebuild; an expensive shared refresh reached from a request is single-flight or deferred to maintenance (a GET uses `ProjectIncrementalForReads` with its deferral, not `ProjectIncremental`). Exceptions: [read-model register](docs/dash/architecture.md). Do not restate the variants above. Rules `KW-STD-SQL-001` to `KW-STD-SQL-003`: [SQLite standard](docs/standards/sqlite/sqlite.standards.md). A shaped path whose test asserts no read shape is a §10 finding for `test-adequacy` (`KW-STD-TEST-001`).

### 9. .NET / C# renderers and tool catalogs

[C# standards](docs/standards/csharp/csharp.standards.md) and the `code-review` skill's C# reference. Escaping: §12.

- The tool catalog is an ordered, pinned list: a change updates the exact-order test deliberately, and capabilities (`filesystem.read`, `process.execute`) stay consistent with sibling tools doing the same thing.
- Link and Markdown rewriting handles titles and balanced parentheses (CommonMark), not just `[x](path)`.
- Block-header appenders put a blank line before untrusted prompt text.
- Digest comparisons compare like with like (SHA-256 hex of the body vs the body).
- A test-only static flag flipped in a `ModuleInitializer` leaves the production branch untested; at least one test runs the real branch.

### 12. Untrusted values reaching an interpreter or a generated document

- **R13** Renderers escape or quote values carrying YAML/Markdown/JSON metacharacters (model ids with spaces or suffixes, `[reasoningEffort=…]`, wildcards `server/*`) and are tested for the *negative* ("coarse wildcard is **not** emitted in the granular render").
- **R13** Pass values as parameters (GraphQL variables, argv arrays, quoted YAML scalars), never by string interpolation.
- **R13** Shell metacharacters: an allowlist, not a denylist (which misses `&`, `|`, `<`, `>`).
- **R13** Match hosts and addresses by parsing, not spelling: `127.0.0.2`, `[::1]` and `2130706433` are all loopback.

### 3. Failure handling that hides the failure

- **R5** No empty or blanket `catch`: catch what you can act on; the rest reaches a visible diagnostic. Filesystem probes: `ENOENT`/`ENOTDIR` mean *absent*; `EPERM`/`EACCES`/`EBUSY`/`IOException`/`UnauthorizedAccess` mean *present but unusable* and surface, never read as empty. Reject e.g. a Python `except OSError:` that publishes or skips, and coercing a wrong shape to empty (`components = []`).
- **R6** Check a "never throws" or "fails closed" contract against every call inside it. Catch filters cover the documented failure set (IO, `UnauthorizedAccess`, Win32, timeout), not just the one seen. Every probe (`lstat`, or `existsSync` then a read) is inside the `try`.
- Await promises or `.catch` them: `void promise` on clipboard, close or flush gives unhandled rejections; fire-and-forget needs an explicit error sink.
- A failed precondition never reports success (an invalid request returning `noop`, exit code 2 reported as clean, an error shown as "no data").
- Error messages carry the cause: check `Buffer` vs string stderr, doubled messages, and advice that cannot fix the error ("check your settings" for a malformed body).
- Reads of a possibly locked or missing store (`getMetadata`, `prepare().get()`), and setup such as `PRAGMA`, are inside the `try`.
- Ordering that matters for crash recovery (receipt then ledger, marker last) is stated in a comment; sibling paths follow it or say why not, and carry or reference that comment.

### 2. Untrusted numbers and shapes

- **R2** `typeof x === 'number'` accepts `NaN` and `Infinity`. Read every untrusted number through one guard: `Number.isFinite`; `>= 0` for counts; `Number.isSafeInteger` for indexes. Never compare an unvalidated value with `>`. Also guard numeric DB columns (`NaN` from a non-numeric value) and divisions.
- **R3** Wire and transcript data (`JSON.parse`, API casts, fields such as `input`, `arguments`) is `unknown` until validated; a cast is not validation. Reject `42`, `[]`, `true` and `null` where an object is expected.
- **R3** Validate every level of an untrusted payload: nested objects, field types, script inputs, API responses including error responses with no data.
- **R3** Parsers reject invalid input: decode strictly (`fatal: true`), forward only allowlisted keys, never invent identity (e.g. a `sessionId`).
- Seat- and tool-written text (a seat file's `file`, `line`, `evidence`, `Budget reached` line; `gh` or `git` JSON) is untrusted input to the review commands: parse numbers with `TryParse` and a range, canonicalise paths inside the error handling, check JSON shape before `GetProperty`, and cap per-run work (model questions, file reads) with a named constant.
- A flat fallback never overrides a present, more specific field; precedence is stated and tested.
- **R4** .NET deserialised values (`as T`, `JsonSerializer`) are null- and shape-checked before use (`"maybe"` is not a valid enum-like string). No `!` on a value that can be null at runtime (merged config, deserialised data, receipts, `TryGetValue` results): guard it or reject it with a validation error.

### 6. Persistence and filesystem

- **R10** Contain every path from a receipt, manifest, archive member or caller: check the canonical full path against the root prefix, and reject rooted paths and `..`.
- **R10** Refuse symlinks before writing or deleting (`lstat`; no-follow delete); a check-then-write that follows one is a finding.
- **R10** Write atomically through an unpredictable temp file (`wx`, `fsync`, rename), not `<pid>.tmp`.
- **R10** Tighten permissions on existing files, not only new ones.
- SQLite copy/open fallbacks never drop committed WAL rows: check the fingerprint/checkpoint before opening a source immutable.
- The KyberDash product database is never migrated in place, and no database here takes an `ALTER TABLE` migration.
- Expand `~` before `path.join`; normalise env-configured directories.
- A zero-record checkpoint is not proof that records were committed.
- Case folding can change string length (`İ`): never reuse offsets from a lower-cased copy on the original string.

### 13. TypeScript for Node (dash engine, capture plugins, MCP, statusline)

- **R12** Module state is per session or instance, cleared by every shutdown path (a global active TUI or live-TUI list leaks across sessions).
- **R12** Copy an object from another component before mutating it; no `delete` on a cached object.
- **R12** Child processes: await only on live state, and attach a stdin error listener for `EPIPE`.
- **R12** Derive a decision from one filesystem read, not two (a second read is a time-of-check race).
- **R12** *(low evidence)* Host handlers are not typed `never[]` or `any[]`.
- Shared registrations across instances: §8.

### 7. Cross-platform (macOS, Linux, Windows): shell, CI, line endings

- `mktemp -t`, `sed -i`, `date` and `stat` flags differ between BSD and GNU: use portable forms or explicit branches, and clean up temp files on every exit path. **R11** On failure, restore state (ownership, stale outputs) and log each retry.
- **R11** Event-dependent workflow values (`base_ref`, empty on `push`) branch on the event and reach the shell through `env`, not interpolation.
- **R11** A list used in two places lives in one place and is read from there.
- **R11** *(low evidence)* Frontmatter and line slicing take the delimiter length from the matched text (`\r\n` or `\n`), never a fixed offset.
- Tests relying on POSIX permissions, symlinks or path separators are skipped or isolated on Windows, and the CI job says so; a job running a subset matches its comment.
- PIDs get recycled: temp-root helpers create unique directories and fail per test, not at module initialisation.
- No host-specific absolute paths (`/Users/<name>/…`) in committed plans, docs or scripts.

### 14. Test infrastructure: shared state, caches, and fixtures

- A cached or shared fixture used by parallel tests is immutable by construction (copy, frozen type, read-only view), not by comment.
- A cache of `Task`, `Lazy` or computed results decides what a failure does; a faulted entry is never kept for the life of the process.
- Sanitised cache keys and directory names cannot collide and handle every separator on every OS; prefer a hash.
- Tests never set environment variables. Other process-global state (`Console.Out` and `Console.Error`, current directory, statics) is restored, and no assertion reads it as a precondition.
- A capture scope outlives the work started inside it, or says it does not.
- A regex or string rewrite that derives a fixture asserts that it matched, in every source format (inline or block list, LF or CRLF).
- Removing a serialising collection or `DisableParallelization` comes with a search for every remaining writer of the state it guarded.
- A cache or temp root that grows per key names its bound or cleanup.

### 8. React and TypeScript UI (KyberDash)

[Display layer](docs/rules/kyberdash-display-layer.md), [composite efficiency ban](docs/rules/composite-efficiency-ban.md), [secondary cost display](docs/rules/secondary-cost-display.md).

- Effect and memo dependencies include every value read (including `text`/content identities); React Query `queryKey` includes every parameter that changes the payload (`full`, offset, limit), or a stale truncated result is served.
- Keys are stable unique ids, never server-controlled strings or synthesised `problem-${index}` ids the server cannot resolve.
- Instances of one component don't share global registrations (highlight names, `id`s, listeners); one's cleanup never clears another's.
- Hidden content (collapsed `<details>`) is excluded from counters and scroll targets, or opened first.
- Live results (match counters, loading, errors) are announced (`aria-live`); 404 → not found, anything else → load error.
- Payload-driven rendering has an error boundary or fallback; a malformed row never takes the view down.
- Don't re-sort or re-key under the user's hands on every incoming event.

## How reviewers use this file

Everything from here down is council reference material.

- **`code-reviewer` council**: each lens takes the sections that match it ([lens map](#lens-map)). The adjudicator discards any finding that does not meet the *Ground rules*.
- **`kw-code-skeptic-v3`**: its workers take sections 1, 3, 10, 11 for every change, and the sections of each technology that changed ([by technology](#by-technology)).
- Each review-lens seat returns `guidance: [<section ids>]` on every finding, for example `guidance: [R8, §1]`.
- Rules tagged with an id (`R2`–`R17`) are cited by that id. Untagged bullets are cited by section number (`§N`), or by heading where a section has none (`Ground rules 6`, `Scope discipline`). Never invent an id for an untagged bullet.
- A `NO FINDINGS` reply names the sections it checked.
- A seat given guidance that returns no attestation is recorded as a council-coverage gap; its findings are not dropped.
- *(low evidence)* marks a rule that rests on one PR or a thin body of evidence.
- §15 is enforced by review, never by a build check, architecture test or guard test (D11, [ADR 0089](docs/adr/0089-every-behaviour-is-testable-through-a-seam.md)), apart from one repository-policy scan for I/O in Domain.
- **Never** cite `scripts/fast-loop.sh` as evidence; only the declared gate suite counts.

## Severity overrides

How this repository grades a class of finding, up or down. A row outranks the shipped lens guidance and the general severity definitions (*Ground rules* 7): host override, then lens guidance, then the definitions. `review seats` gives each seat the rows for its lens and the changed files; a seat that applies one writes `override: <Id>` on the finding, and the verdict grades the finding at the row's severity and records it. Severity: `critical`, `major`, `minor` or `nitpick`. Applies to: lens or technology names, comma-separated; empty for every seat. Add a row only for an opinion the owner has stated.

| Id | Finding class | Severity | Applies to | Why |
|---|---|---|---|---|
| SO-1 | File or type placed against the documented project, layer or folder structure | major | model-placement, csharp | The owner grades correct placement of files in the C# projects as a major maintainability issue. |

## Lens map

Each seat gets its lens row, the technology rows that match the diff, and the *Ground rules*. A refuter gets the same sections as the seat it refutes. The three triage seats (duplicate-implementation, static-analysis-triage, dependency-supply-chain) get *Ground rules* and *What not to flag* only.

### By lens

| Lens | Take these sections |
|---|---|
| intent-alignment | Scope discipline, 11, 16 |
| correctness | 1, 2, 3, 5, 6, 7, 13, 15, 16 |
| security | 2, 4, 5, 6, 12 |
| authz-tenancy | 6, 12 |
| di-composition | 15 |
| model-placement | Ground rules only |
| prior-art | 5 |
| duplicate-implementation | Ground rules and *What not to flag* only |
| test-adequacy | 10, 15 |
| test-infrastructure | 4, 10, 14 |
| documentation-accuracy | 11, Scope discipline |
| static-analysis-triage | Ground rules and *What not to flag* only |
| performance | 4, 13 |
| blast-radius-revertibility | 3, 6, 11 |
| supportability | 3 |
| dependency-supply-chain | Ground rules and *What not to flag* only |
| infra-workflow | 7, 12 |

## Technology map

### By technology

The sections named here are sections of this file. Only the technologies with a file under `references/` also have a standalone checklist; `shell` and `agent-prompts` use these sections alone.

| Technology | Files | Take these sections |
|---|---|---|
| azure | Azure resource definitions | 12 |
| csharp | `*.cs`, `*.csproj` | 2, 3, 5, 6, 7, 9, 10, 12, 14, 15, 16 |
| github-actions | `.github/workflows/*.yml`, `templates/github-actions/*.yml` | 7, 12 |
| pulumi | Pulumi programs | 12 |
| python | `*.py` and embedded Python | 2, 3, 4, 5, 12 |
| react | `*.tsx`, `*.jsx`, React UI `.ts` | 1, 2, 8, 15, 16 |
| sql | `*.sql`, migrations | 4, 6 |
| sqlite | `**/Sqlite*.cs`, `dash/server/KyberDash.Data/Repositories/**`, `dash/server/KyberDash.Domain/Schema/**` | 4, 6 |
| typescript | Node `*.ts`, `*.mts`, `*.cts`, `*.mjs` outside a React UI | 1, 2, 3, 4, 5, 6, 10, 12, 13, 14, 15, 16 |
| rust | `*.rs`, `Cargo.toml`, `build.rs` outside Tauri | 3, 6 (no Kilo evidence) |
| tauri | `src-tauri/**`, IPC, capabilities | 6, 12 (no Kilo evidence; also load the rust and react rows) |
| go | `*.go`, `go.mod` | 3, 6 (no Kilo evidence) |
| shell | `*.sh`, `*.bash`, `scripts/**` | 3, 6, 7, 12 |
| agent-prompts | `products/**/agents/**/*.md`, `**/SKILL.md`, skill `references/*.md`, `docs/plans/**`, `docs/archive/**` | 11, Scope discipline |

Single tasks are not reviewed by an agent: the developer's deterministic `task-gate` covers the mechanical checks, and everything judgemental is council-owned.

## Finding format

The council's seats use the shape in their agent file. Anyone else gives severity, file and line with a quote, section or rule id, input → wrong result, and the fix with its test.

## Maintaining this file

Add a rule when the same class of finding appears in three or more reviews across at least two PRs, or when it extends an existing rule; below that, add an example bullet under the nearest section. Delete one that stops recurring. Link the rule it derives from instead of restating it. The rules were distilled from Kilo and CodeRabbit findings on Kyber-Weave pull requests: about 100 from 30 Sep to 14 Oct 2026, and 125 Kilo inline comments on PRs #407-#439, with the fixes that were accepted.

An automated reviewer may read only the start of this file. Order the rules project-specific and most used first. §8, general UI rules that are rarely cited, stays last and may fall past the 19,953 characters Kilo keeps; a content test fails when anything before it no longer fits. A new severity override also states its severity on a rule before §8.
