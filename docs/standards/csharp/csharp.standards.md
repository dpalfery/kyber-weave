---
id: standards/csharp
title: "C# coding standard"
doc-type: coding-standard
status: current
technology: csharp
owner: dpalfery
last-reviewed: 2026-11-26
---

# C# coding standard

How C# is written in this repository. Agents and skills resolve this document as
`<csharp-coding-standard>` in the repository root `AGENTS.md`, so what it says here outranks
the defaults a portable agent shipped with.

This is not a summary of the C# language documentation. It records the decisions this
repository has made and would otherwise have to re-argue in review.

## Naming and layout

### Dependencies

`KyberWeave.Application` takes few packages, and adding one needs a justification you
can state. The reasoning is in [`AGENTS.md`](../../../AGENTS.md): every dependency this
library takes is one every host repository takes with it.

Project references form a DAG; shared contracts live in a contracts library, never in a cycle.

## Coding standards

### Style the analyzers already enforce

`.editorconfig` is authoritative; this section only names the choices that surprise people
coming from other .NET repositories.

- **Explicit types, never `var`** — including where the type is apparent. `csharp_style_var_*`
  is `false:warning` in all three positions. `KyberWeave.sln.DotSettings` sets ReSharper's
  var preferences to `UseExplicitType` to match, so Rider and ReSharper in the editor suggest
  explicit types rather than `var`. The file only configures the editor now; no gate reads it.
- **File-scoped namespaces.**
- **Predefined type keywords** — `string`, `int`, `bool`, never `String` or `Int32`.
- **Allman braces**, and a new line before `else`, `catch` and `finally`.
- **`System` usings first**, in one group with the rest.
- LF endings, four-space indent, final newline, no trailing whitespace. Two spaces for YAML,
  JSON, and MSBuild files.

### Types

**Seal by default.** Public types are `sealed` unless something derives from them. Inheritance
in this codebase is a deliberate extension point, not the default shape of a class.

**Records for values, classes for behaviour.** A record models a value the code passes around
and compares — `ScaffoldedFile`, `ConfigRegEntry`, `Diagnostic`. Something with dependencies
or lifetime is a class.

**Enums are closed vocabularies.** Adding a member to `DocType` or `Severity` is a change to
the product's ontology, not an authoring convenience, and it moves together with the
configuration defaults, the parser, and the documentation that describes it.

**An injected service is required.** Its constructor parameter has no default value, and the body has
no `?? new Something()`: either one hides a missing registration until the wrong service runs. A rule
in `.kyber-weave/review-rules.json` checks this in changed code.

**Nullable is enabled.** A nullable annotation is a claim; do not answer a warning with `!`
when the honest fix is a check or a different signature.

### Comments explain why, not what

The most consistent habit in this codebase, and the one most worth keeping. Types and
non-obvious methods carry `<summary>`, and a `<remarks>` block gives the reasoning behind a
decision a reader would otherwise find arbitrary — why the CodeGraph index is read through the
`sqlite3` CLI rather than `Microsoft.Data.Sqlite`, why the host config is edited as text rather
than round-tripped through a YAML emitter, why plans are demoted in ranking.

Write that block at the point the decision is made. A rationale in a commit message is a
rationale nobody reads.

### Errors and diagnostics

Parsers fail closed (KW-STD-INPUT-001). Code that parses or converts a value from outside the process refuses any input it does not recognise, with an error or diagnostic that names the input; it never silently drops, defaults or coerces it. The one exception is an unknown field in a format whose specification says to ignore unknown fields, and the code names that specification where it skips the field.

**Catch what you can name.** Operational failures are caught by type — `IOException`,
`UnauthorizedAccessException`, `YamlException`, `InvalidDataException` — and translated into a
diagnostic or an exit code. A bare `catch (Exception)` around code that can fail for a reason
you have not thought about hides the reason.

**Never swallow.** A failure that produces no diagnostic, no exit code and no log line is
indistinguishable from success.

**A diagnostic carries a hint.** A finding that cannot be acted on is noise. Where a
nearest-match suggestion is computable — the closest catalog component, the closest known id —
offer it.

**Rule ids are permanent.** A `KW-*` id is what suppressions, SARIF baselines and code-scanning
alerts key on. Add new ids; never reuse or renumber one.

### Output

CLI output goes through `AnsiConsole`, never `Console.WriteLine`. Any value that came from a
file, a configuration, or an operator is passed through `Markup.Escape` before it reaches
markup — a path containing brackets otherwise corrupts the render or throws.

### SQLite

SQL in this repository is SQLite. How a database is opened, how the KyberDash canon
schema changes, and how values are bound is the
[SQLite coding standard](../sqlite/sqlite.standards.md), resolved as
`<sqlite-coding-standard>`.

## Testing

### Design for unit tests: interface first

Every class that does work is written so a unit test can exercise its behaviour in memory. That is
a design rule, not a testing one: such a class takes its collaborators as interfaces through its
constructor, and every outside resource is reached through a seam. The seam register
([`docs/reference/seams.md`](../../reference/seams.md)) names each seam, its adapters and its fake,
and the exceptions (sealed framework types that may be used directly);
[ADR 0089](../../adr/0089-every-behaviour-is-testable-through-a-seam.md) is the decision behind it.
Adapters are proved against the real resource by their contract suite, composition roots by a
smoke test, and data-only Domain types need no seam.

So the default test for new behaviour is an in-memory unit test against the interface. The other
two kinds are the exceptions with their own homes, which `AGENTS.md` names: an integration test
proves an adapter or a whole flow against the real resource and runs in CI only, and a content test
reads shipped content through the corpus seam. When the only way to test a behaviour is through a
real disk, process or network, the seam is missing: add it, then write the unit test.

### Tests

Test authorship follows `<test-coding-standard>`. Language-level C# in test files follows
this document.

## Commands

### The build is the first reviewer

`TreatWarningsAsErrors` is on with `AnalysisMode=all` and `AnalysisLevel=latest-All`. A
warning fails the build, which means the analyzers — not a reviewer — are what catch the
mechanical problems.

Consequences worth stating:

- **Fix the cause, not the symptom.** Adding an id to `NoWarn` in `Directory.Build.props` is
  a decision about the whole repository, and it needs a reason you can state in the file.
- **NuGet audit failures at high or critical severity fail the build.** Low and moderate stay
  warnings so advisory noise does not block unrelated work.
- **Analyzers run during build, not in a separate task gate.** Because `dotnet build`
  runs all Roslyn analyzers with `TreatWarningsAsErrors=true` under `AnalysisMode=all`,
  developer task-gates (`review.task-gates`) omit `dotnet format analyzers`, saving ~24s
  per task with zero loss of analyzer coverage.
- **Build files stay SDK-style, with the baseline in one place.** Root `Directory.Build.props`
  holds the repository baseline (analysis level and mode, `Nullable`, `ImplicitUsings`,
  `LangVersion`, warnings as errors), and a project file does not repeat it. A nested
  `Directory.Build.props` chains the parent with `GetPathOfFileAbove`; otherwise MSBuild loads
  only the nearest file. Properties a project may override go in `.props`; anything that reads
  final project properties goes in `.targets`.
- **A custom target is guarded and incremental.** Use built-in tasks (`Copy`, `Delete`,
  `MakeDir`, `WriteLinesToFile`) rather than `<Exec>`, and build paths with `NormalizePath` or
  `Path.Combine`, never with a drive letter. A target that runs a tool or generator is guarded
  with `'$(DesignTimeBuild)' != 'true' and '$(BuildingProject)' == 'true'`, declares `Inputs`
  and `Outputs` (or writes a stamp file with `Touch`), writes under `$(IntermediateOutputPath)`
  and adds the files to `Compile` and `FileWrites`. Generation is deterministic: no
  `DateTime.UtcNow` in generated code.
- **Build once, restore once.** Multi-step CI restores once, then uses `--no-restore` for build
  and `--no-build` for test, with NuGet cached on the lock files or projects; end a CI job with
  `-p:NodeReuse=false` so workers hold no file locks.
- **A format gate's exit 0 does not prove a project file was checked.** `dotnet format
  --include` accepts a `.csproj`, `.props` or `.targets` path and exits 0 without formatting
  anything, because it rewrites C# documents; a path that does not exist behaves the same way.
  Measured on Linux, Windows and macOS for all three verbs. Those globs in a gate's `include`
  buy **selection** — a change to one of those files makes the gate run instead of selecting
  nothing — and never coverage of the project file itself.
- **A rule with an analyzer is enforced by it, through a ratchet.** The design and code rules
  (KW-STD-CS-001 to KW-STD-CS-021 in [`csharp.rules.md`](csharp.rules.md)) name the analyzers that
  enforce them. An analyzer whose rule the codebase still breaks is held at suggestion in
  `analyzers/ratchet.globalconfig`; `dotnet build KyberWeave.sln -c Release -p:KwAnalyzerAudit=true -p:TreatWarningsAsErrors=false`
  and the same for `dash/server/KyberDash.sln` list every remaining violation as a warning without
  failing, because the ratchet governs both solutions. The change that brings an analyzer
  to zero in both deletes its line, and from then on it fails the build. A line is never added
  back. The Sonar ids in `NoWarn` are inert: SonarAnalyzer is not referenced. The ratchet file is the
  exception list for the analyzed rules the codebase still breaks, and the baseline table in
  [`the remediation todo`](../../todo/csharp-standards-remediation.md) is the count. A location
  list copied here would go stale on the next remediation pull request; those two move with it.
- **No ReSharper command-line tools.** InspectCode is not a gate here: it can write its
  report and then never exit ([ADR 0075](../../adr/0075-inspectcode-is-removed-from-the-squad.md)).
  Static analysis is the compiler and analyzer warnings from the build gate.

### Build files

- Never write generated files into the source tree during a build, or leave a property
  condition unquoted (`'$(Prop)' == 'true'`).

### Build diagnostics

- Rebuilds with nothing changed: `dotnet build -v:diagnostic -fl -flp:logfile=diag.log`, then
  search for `Building target '<T>' completely` and `Input file ... is newer than output file`.
- Slow build: `dotnet build -fl -flp:"logfile=perf.log;performancesummary"` for target and task
  timings, or `dotnet build /bl:build.binlog` and open it in the MSBuild Structured Log Viewer.
- Several CLI commands in one job: set `DOTNET_CLI_USE_MSBUILD_SERVER=1` so MSBuild Server stays
  warm between them. It is opt-in before the .NET 11 SDK and gains little in a one-command job.

## Security and data handling

### Safe filesystem enumeration

Any recursive filesystem walk over a user-controlled root must not use `SearchOption.AllDirectories`
or `RecurseSubdirectories = true` directly, because .NET invariably follows directory symbolic
links during such recursion ([dotnet/runtime#52666](https://github.com/dotnet/runtime/issues/52666)).
This can cause the walk to escape the intended directory boundary.

Instead, walk one level at a time using `new DirectoryInfo(dir).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = false, AttributesToSkip = 0 })`,
and for each entry check `entry.LinkTarget is not null` to detect a symlink. `AttributesToSkip = 0`
keeps the recursive overload's behavior: the default skips `Hidden`, which Unix sets on every
dot-prefixed name. Skip any entry that is itself a symlink — do not descend into symlinked
directories, do not yield symlinked files, and never call `ResolveLinkTarget` (which opens
symlinks, potentially reaching outside the root). See [`DocsRootWalk.EnumerateContainedFiles`](../../../src/KyberWeave.Data/FileSystem/DocsRootWalk.cs)
in the codebase for the canonical implementation of this pattern.

For a single configured path, such as the catalog, check each directory below the root outermost
first, then the file's `LinkTarget` before `File.Exists`, which follows a link on Unix.
`DocsRootPath.IsContainedFile` implements this.

This per-entry guarantee applies only below the root the walk starts from. Whether that root may
itself be a symlink is the caller's decision, outside this pattern.

### Database interaction: in-process ADO.NET over CLI subprocesses

For application-level database interactions (application stores, telemetry persistence, caches, sessions), always use in-process ADO.NET / managed data access providers (`Microsoft.Data.Sqlite`, `System.Data.Common`), **never** the `sqlite3` CLI via subprocess spawning (`Process.Start`).

Shelling out to an external CLI binary for application database queries introduces severe performance and operational hazards:
- Process-spawning overhead (`fork`/`exec`) under high concurrency exhausts process IDs and causes OS allocator lock contention.
- It prevents connection pooling, prepared statements, and transactional batching in memory.
- Large payloads must be streamed across standard I/O pipes and re-parsed, creating artificial memory bottlenecks.

The `sqlite3` CLI is permitted only for isolated, out-of-process developer maintenance tools or decoupled indexers (such as reading an external CodeGraph repository index). All runtime application-level database interaction must use managed in-process database providers.

## Done checklist

### Completion

A finishing worker builds once, runs the test classes its change touches, and passes the format
check. Nothing here runs the whole suite: the review council's `test` gate and CI run it, and a
cross-cutting change is no exception. Run these `dotnet` commands directly from the repository root.

```bash
dotnet build KyberWeave.sln -c Release
dotnet test tests/KyberWeave.<Project>.Tests/KyberWeave.<Project>.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~<Class>"
dotnet format KyberWeave.sln whitespace --verify-no-changes -v minimal
dotnet format KyberWeave.sln style --verify-no-changes --severity warn -v minimal
```

`dotnet format` is the only formatter. ReSharper `cleanupcode` is not used: it can finish its work and then never exit (ADR 0074).

- **Build first, and let the later runs reuse it.** The build is where the analyzers run, so a
  warning stops here rather than at review; `--no-build` on the test line is safe only after it.
- **A filter names a class by its fully qualified name.** A short class name runs zero tests and
  exits 0, so read the total and treat zero as nothing verified. A filter that matches nothing is
  a wrong class name, not a pass.
- **The format check is two verbs**, `whitespace` and `style`, because the council runs both as
  blocking gates (`format-whitespace` and `format-style`). Either one failing is a finding no test
  catches.
- **A faster loop after one build** runs the compiled assembly directly:
  `dotnet tests/KyberWeave.<Project>.Tests/bin/Release/net10.0/KyberWeave.<Project>.Tests.dll -class "<namespace>.<Class>"`.
  With `--artifacts-path <dir>` the same assembly is at `<dir>/bin/KyberWeave.<Project>.Tests/release/`
  (the configuration is lowercase in that path). The
  [test standard](../test/test.standards.md#completion) gives the full runner contract.
- **Dev agents never run the full suite.** `kyber-weave review gates` refuses `full-suite: true`
  gates (`test`, `ts-test`, `cargo-test`) unless the caller passes `--council` or stdin is a
  terminal. Only the review council and CI pass `--council`.
