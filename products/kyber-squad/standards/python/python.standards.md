---
id: standards/python
title: "Python coding standard"
doc-type: coding-standard
status: draft
technology: python
owner: unassigned
last-reviewed: 2026-11-22
---

# Python coding standard

How Python is written in this repository. Agents and skills resolve this document as
`<python-coding-standard>`.


When this standard is in `status: current`, it is the rule for this technology in this
repository. Portable agents ship no built-in default to fall back on. While it is in
`status: draft` it is a proposal, but a worker never stops for it: it uses the draft as the
best available guidance and names the draft standard it relied on in one line of its report.

> Template. Set `owner` to a row in `catalog.md`, review the decisions below, and promote
> `status` to `current`. Every choice here is a guess about a repository this template has
> never seen — reversing one is the point of the standard being project-specific.

## Naming and layout

### Stack

- **Language:** Python 3.12 or later. New modules target the version pinned in
  `.python-version` / `requires-python` in `pyproject.toml` — those two must agree.
- **Packaging:** `pyproject.toml` (PEP 621) is the single source for metadata and tool
  configuration. Do not add a second `setup.py` or a competing `setup.cfg`.
- **Dependencies:** applications pin exact versions; libraries use compatible ranges.
  Split optional extras rather than one undifferentiated requirements file: runtime,
  `dev`, and `prod` where those environments actually differ.
- **Environments:** one virtual environment per repository (`venv`), created from the
  pinned interpreter. Conda is acceptable only when the host already uses it; do not
  introduce a second environment manager beside an existing `venv`.

Application code consumes collaborators through constructors or function parameters. It
does not create clients, connections, or clocks internally, and it does not read a
global singleton for something a caller could pass.

### Images

`devops` owns Dockerfiles. When this service is containerized, the image is
multi-stage, runs as a non-root user, and puts the apt (or equivalent) layer before the
application layer so dependency changes do not bust the runtime cache. Say so when handing
the image need off; do not write the Dockerfile here.

## Coding standards

### Types and documentation

- **Public functions are annotated.** Use built-in generics and `X | None` (PEP 604), not
  `typing.List` and `Optional`. New module-level names are annotated too; a bare `x = []`
  at module scope is not a type.
- **Docstrings on public API**, Google style, including Args, Returns, and Raises when
  those are not obvious from the signature. Document what a reader cannot infer: what
  raises, what is mutated, what the units are. NumPy style is the defensible alternative;
  pick one repository-wide.
- A type checker in CI (`mypy --strict`, or Ruff's type rules at the equivalent strictness)
  is worth more than either. Public-API type coverage is 100%; a warning is a failed check.

### Shape

- **One clear purpose per function or class.** A function that needs a comment to explain
  its middle is two functions.
- **Explicit over implicit.** Clear code beats cleverness. A one-liner that requires a
  pause to parse is not Pythonic; it is compressed.
- **Early returns.** Guard clauses reduce nesting. Do not wrap the real work in `if ok:`.
- **Inject dependencies.** Pass clients, clocks, and configuration in. A function that
  constructs its own `httpx.Client` or reads a process-global is not testable without
  patching internals.

Prefer a factory function when construction needs configuration. Prefer a context manager
(`@contextmanager` or a class with `__enter__` / `__aenter__`) for anything that must be
closed. A repository abstraction owns data access; a strategy abstraction owns an
algorithm the caller might swap. Do not introduce either pattern where a function would
do.

### Correctness

- **Never a mutable default argument.** `def f(x: list | None = None)` and build inside.
- **Prefer the right structure** — a set for membership, a dict for lookup, a generator
  for a stream that does not fit in memory.
- **`is` compares identity, `==` compares value.** `is` against a literal is a bug waiting
  for a Python version to change.
- Concurrent I/O uses `asyncio.gather` (or `TaskGroup`) rather than a sequential loop of
  awaits. Do not mix blocking I/O into an async function.

### Bug fixes

- Start from a repro: a failing test, command or snippet.
- Run the focused check that would have caught the original mistake. If a verification tool
  is unavailable, keep the change narrow and say what remains uncertain.
- Report the facts that changed the decision (diagnostic code, Pylance setting or feature,
  type, call site, failing input, test result), not speculation.

### Errors

- **No bare `except:`.** Catch the exception you can name and handle.
- **Log with `logger.exception`** inside a handler, so the traceback survives. A silent
  `pass` in an `except` block is a decision to hide a failure — if that is genuinely
  intended, the comment must say so.
- Let unexpected exceptions propagate. Wrapping everything in a top-level catch turns a
  diagnosable crash into a mystery.
- Production services log structured events (not `print`), expose a health check for the
  dependencies they need, and fail closed rather than returning a guessed value.

## Testing

### Tests

Test authorship follows `<test-coding-standard>`. This standard requires that the code
be testable: dependency injection, mockable interfaces, no global state. A task whose deliverable
is tests goes to a developer tier like any other.

## Commands

### The formatter is the first reviewer

Ruff (or Black plus isort) and the type checker are authoritative for formatting and
mechanical rules. Do not restate those rules here, and do not merge code that fails them.

The two settings worth stating because tools disagree about them:

- **Line length is 88** — the Black and Ruff default. PEP 8's 79 is also defensible; pick
  one in `pyproject.toml` and let the formatter apply it.
- **Imports are sorted and grouped** by Ruff or isort: standard library, third party,
  local. Prefer `from X import Y` for names used more than once; do not hide a module
  behind a star import.

snake_case for functions and variables, PascalCase for classes, SCREAMING_SNAKE_CASE for
constants.

### Pylance tooling

Use the Pylance tools when they are available; without them, use the type checker, a focused
snippet or a test, and say what stays unverified.

**Gathering facts.** Use the lightest evidence that settles the question, and escalate when it
does not:

1. Language facts from code intelligence (`pylanceLSP`, `pylanceSemanticContext`): types,
   diagnostics, references, signatures, base classes, overrides, call sites. Use
   `pylanceCheckSignatureCompatibility` before or after a signature change, and
   `pylanceImports` with `pylanceInstalledTopLevelModules` for unresolved imports.
2. Workspace facts (`pylanceSettings`, `pylancePythonEnvironments`, `pylanceWorkspaceRoots`)
   for settings, the selected interpreter and roots.
3. Execution facts: a focused snippet (`pylanceRunCodeSnippet`) or a test for a value or
   input/output case.
4. Debugger facts (`pylancePythonDebug`) for a branch, exception, loop iteration, closure,
   subprocess, mutable state or frame-local value.
5. Reasoning yields hypotheses; name an assumption as a hypothesis until a tool or test has
   verified it.
6. Check generated code with `pylanceSyntaxErrors` / `pylanceFileSyntaxErrors` before calling
   it ready. To explain a diagnostic, fetch the exact rule code first.

**Automated refactoring.** `pylanceInvokeRefactoring` takes one file and one refactoring name;
a workspace-wide pass is many single-file calls.

- Scope: take the files the user named, or get `pylanceWorkspaceRoots` then
  `pylanceWorkspaceUserFiles` and filter to the requested folder. Keep the scope exact. A
  workspace-wide pass runs in batches (for example 50 files) and reports after each; when the
  filtered set is far larger than the request implies, confirm the scope before the first
  call.
- Names: `source.unusedImports`, `source.convertImportFormat`, `source.convertImportStar`,
  `source.convertImportToModule`, `source.renameShadowedStdlibImports`,
  `source.addTypeAnnotation`, `source.fixAll.pylance`. Compose by running one pass across the
  whole set, for example `convertImportStar` then `unusedImports`.
- Modes: `mode="edits"` or `"string"` previews without changing files; `"update"` (the default)
  applies. Preview first for a broad or ambiguous request. A preview-only request ("show me",
  "what would change") summarizes the would-be edits and waits for confirmation; apply with
  `update` only when the user clearly asked.
- `source.fixAll.pylance` applies whatever the Pylance settings configure; use the settings and
  diagnostics tools to answer what fix-all includes.
- Track changed, no-op and error files separately; a file with no edits is a no-op, not a
  manual cleanup.
- In a VS Code chat, `update` edits editor buffers, not disk: save before a terminal check,
  and use Pylance or editor-visible tools for immediate checks.
- After a larger refactor run the most relevant validation, then report the names used, the
  scope, changed/no-op/error counts, files saved before terminal validation, and files skipped
  by the user's filter.
- A manual edit after an automated refactoring stays separate and is explained.
- Do not use it for semantic rename, reference search or signature-impact analysis.

**Pylance documentation.** For a claim about Pylance settings, diagnostics or behaviour, call
`pylanceDocuments` with `action="search"`, then `action="fetch"` on the best result and on each
referenced document you need (never read referenced paths from disk). Use `pylanceSettings`
for effective settings and `pylanceLSP` for a specific Problems entry. Say when the docs do
not cover it. Source search is not official product guidance: Pylance claims come from its
docs. Name the setting, diagnostic code or feature that changed the answer.

## Security and data handling

### Safety

- No `eval`, no `exec`, and no `pickle` on data you did not produce. `yaml.safe_load`,
  never `yaml.load`.
- `subprocess` takes an argument list; `shell=True` with interpolated input is a shell
  injection.
- Secrets come from the environment or a secret store.
- Database queries are parameterized. String concatenation into SQL is an injection.
- Do not trust a return value you have not typed.

## Done checklist

### Completion

```bash
python -m venv .venv
.venv/bin/python -m pip install -e ".[dev]"
ruff check . && ruff format --check .   # lint, then the format check
mypy --strict
python -m build                          # the build: a wheel and sdist from pyproject.toml
pytest <path>::<test_name>               # the tests covering your change
```

Ruff is the formatter, and `ruff format --check` reports a file it would rewrite without writing
it. `python -m build` is the build — it proves the package metadata and the module layout resolve
from `pyproject.toml` alone, which an editable install does not. The `pytest` line is the test command,
filtered to the tests covering your change; the unfiltered run is the gate the review council and CI run,
and a dev agent never runs it.
