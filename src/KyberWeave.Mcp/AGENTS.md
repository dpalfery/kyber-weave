# KyberWeave.Mcp

The `kyber-weave-mcp` binary. A stdio MCP server exposing the documentation graph to
agents.

Read [`/AGENTS.md`](../../AGENTS.md) first for repository-wide rules.

## Never write to stdout

**stdout is the JSON-RPC transport.** One stray line corrupts it and the client reports a
protocol error with no useful detail.

- No `Console.WriteLine`, no `AnsiConsole`, no `Console.Out` — anywhere in this project or
  in a code path it reaches.
- Logging is pinned to stderr in `Program.cs` via `LogToStandardErrorThreshold =
  LogLevel.Trace`. Do not relax it.
- This is why the server is a **separate executable** from the CLI rather than an
  `mcp` subcommand of `kyber-weave`: the CLI is built on Spectre.Console, which writes to
  stdout. Separate entry points make the corruption structurally impossible instead of a
  matter of discipline. Do not merge them.

## Composition root

`Program.cs` constructs the single `DocumentIndexHost` and hands it the factories Core
needs. Tools receive it by injection. Application never builds these itself — see
[`../KyberWeave.Application/AGENTS.md`](../KyberWeave.Application/AGENTS.md).

Repository root resolution order is `--repo-root`, then `KYBER_WEAVE_REPO_ROOT`, then the
working directory. The working directory is accepted only when it contains a Kyber-Weave
host configuration created by `kyber-weave docs init`; the server never walks up to a parent
Git repository and never serves an unbound default corpus. A missing binding is reported on
stderr with an actionable `kyber-weave docs init` command.

**Every `DocsTools` constructor parameter must be a type the container registers.** The SDK
constructs the tool type from the container on each call (`ActivatorUtilities.CreateInstance`),
so a parameter it cannot resolve is an invocation error the client sees as "An error occurred
invoking ...", while `tools/list` still answers. A bare primitive is never resolvable: the root
these tools answer for travels as `DocsHostRoot`, which `AddDocsHostServices` registers.
`McpCompositionRootTests` constructs every tool type from the container the server builds, so a
new parameter with no registration fails the build rather than the first tool call.

**`--any-repo` starts the server with no bound root** (`McpServeMode.Parse`, branched on in `Program.cs`).
Combined with `--repo-root` or `--expect-root` it is a conflict: `KW-MCP-ROOT-003` on stderr, exit 1. In this mode
`KYBER_WEAVE_REPO_ROOT` and `KYBER_WEAVE_EXPECT_ROOT` are ignored and `AddAnyRepoDocsHostServices` registers only
`DocsRootRegistry.ForAnyRepo`, none of the root-bound services. `DocsTools` therefore has two public constructors
and the SDK's `ActivatorUtilities` picks the longest one the container can satisfy: the root-bound one in bound
mode, `DocsTools(DocsRootRegistry)` in any-repo mode. The root-bound fields live in a private `BoundRoot` read
through `Bound`, which throws in any-repo mode; in that mode `Redirect` never returns null, so a tool body after
its `Redirect` line only runs bound. Provenance for refusals goes through `ProvenanceLine()`, which prints
`provenance: root=(none) mode=any-repo` with no root. `DocsServerInstructions.Configure(options, anyRepo)` adds
the paragraph telling agents `projectPath` is required. A new tool needs no extra work here as long as it starts
with `Redirect`. `McpCompositionRootTests` builds both containers and calls a tool in each.

After resolution, an optional client assertion is checked: `--expect-root <path>`, or
`KYBER_WEAVE_EXPECT_ROOT` when the flag is absent, must name the resolved root or the server
refuses to serve — `KW-MCP-ROOT-002` on stderr, exit 1. The flag wins over the environment.
This is the rail against a same-named server pinned to another checkout by a global or
headless harness config; it does not replace correct project-local wiring.

## Tools return text for a model, not data for a program

`DocsTools` formats results as prose an agent reads. Three properties matter when editing:

**Cap everything.** Sections at `SectionCharCap`, joins at `JoinCap`, documents by the
caller's budget. A retrieval tool that returns a whole corpus is a slower grep.

**Say when the answer is weak.** A miss reports that it is a real miss and how many
documents were considered, so the caller knows it may now fall back to grep. An
unresolvable code join prints `(unresolved)`. An ambiguous one is annotated
`(+N other same-named)` so the reader verifies instead of trusting.

**Name what was omitted.** Excerpts list the headings that did not fit, and distinguish
dropped-for-space from dropped-for-irrelevance — only the former makes asking again with a
larger budget worthwhile.

Adding a tool means adding an `[McpServerTool]` method with a `[Description]` written as
routing metadata: a capability clause, then the conditions that should fire it. Only the
broadest tool in the set carries an exclusion; the rest state their territory positively.
Write descriptions in the requester's words ("runbook", "how to run"), not the project's
("governed corpus", "code joins"). The documentation-first rule also lives in
`DocsServerInstructions`, which clients load before the model weighs any tool; keep the two
consistent.
Every tool response must also lead with the shared provenance header — the absolute root, the
branch, the git directory the repository's worktrees share, the short HEAD revision with dirty
marker, and the live document count — so a caller can tell which corpus answered, and about which
revision. `CorpusProvenance` formats it, `docs_get_source_repository_and_revision` returns it alone, and the
header is emitted whole while any budget is taken from the body.

**Compare `repo=`, not `root=`.** A second worktree of this repository has a different `root=` and
the same `repo=`, which is a different checkout of the same repository and a legitimate answer about
another branch; only a different `repo=` is the wrong repository. `branch=` says which revision the
answer describes. Adding a field to the header means teaching `McpLiveProbe`'s trailing-metadata
regex the same field, or `mcp.root` starts failing on a healthy server.

## One root at startup, any worktree per call

Every tool takes an optional `projectPath`. `DocsRootRegistry` resolves it with git to a worktree
of the same repository as the server root (equal common git directory) and refuses anything else;
the per-root objects (document host, analysis reader, CodeGraph schedule) live in a `DocsTools`
built per root, kept in a four-entry least-recently-used set. Omitted means the server root. In any-repo mode there is no server root: `projectPath` must name a directory
inside a git repository whose top level has a host configuration, the registry holds four roots in total, and a
path already resolved is cached (64 entries) so repeated calls spawn no git. A root's tools are built outside the
registry lock, and two racing first calls end with one shared instance; an evicted entry is only unlinked, since
nothing in `DocsTools` is disposable, so a call holding it finishes on it.
A new tool must take `projectPath` and start with `Redirect(projectPath, ...)`.

## Three tools change files: two plan lifecycle tools and the deliver tool

`docs_finalize_approved_plan_and_write_task_file` and `docs_archive_plan_after_closeout_is_complete`
(`DocsTools.PlanLifecycle.cs`) write only plan lifecycle files. Each is a thin wrapper over a Core.Docs
class the CLI also runs (`PlanFinalize`, `PlanCloseout`), requires `projectPath`, refuses any path
that is not a plan file under the plans folder, and changes nothing on a refusal. Keep any new
writing tool to that shape: the check and the write live in Core, the tool only formats the result
([ADR 0078](../../docs/adr/0078-the-conductor-finalizes-and-archives-plans-through-two-docs-tools.md)).

`docs_push_run_branch_and_open_draft_pull_request` (`DocsTools.Delivery.cs`) has the same shape over
`RunDelivery`, which `kyber-weave run deliver` also runs. It is the one tool that reaches outside the
machine (`OpenWorld = true`): it pushes the run branch and creates or updates its draft pull request
with `gh`. Its only local write is a commit of plan files the archive left staged. Its git and gh
calls go through an `IProcessExecutor` that tests replace (`DeliveryExecutor`), so no test contacts
GitHub ([ADR 0081](../../docs/adr/0081-the-conductor-delivers-a-run-through-one-docs-tool.md)).

## One tool runs the doctor

`docs_run_tooling_check_and_repair_code_index` (`DocsTools.ToolingCheck.cs`) is the run-start tooling check for a
caller with no shell. It has the same shape as the writing tools: a thin wrapper
(`ToolingCheckService`) over `IRepositoryDoctor` in ensure mode, which `kyber-weave doctor --ensure`
also runs, with `projectPath` required. It writes only what that command writes: the checkout's
`.codegraph/` index, tracked files the index run rewrote (restored), and the post-checkout hook block.

- **The response is the CLI's.** After the provenance line and `result: passed | failed`, the check
  lines come from `DoctorReportLines`, which the CLI's renderer also prints, then `EXIT: <code>` last.
- **The exit code alone decides the failure token.** Any non-zero code adds the whole line
  `STATUS: TOOL_FAILURE` above `EXIT:`. The doctor has already applied `stop-on-tool-failure`, so the
  tool never reads that setting itself.
- **It skips the CodeGraph gate**, because it is the repair for that gate.
- **A held CodeGraph lock is a passing warning, never a rebuild.** The doctor retries the sync
  briefly, then reports `PASS codegraph.index warning: …` and proves the index on disk.
- **Its children never reach stdout.** git and CodeGraph run through the bounded process executor,
  which captures both streams; tests replace it and the server executable the check starts.

## Staleness is handled for you

`DocumentIndexHost.Current()` rebuilds whichever half has gone stale on each call. Do not
add caching in the tools layer.

## The server keeps the code graph fresh, and fails its tools

The joins these tools report come from `.codegraph/`, and the server is the only route to them
for a role with no shell. `CodeGraphFreshness` refreshes that index on tool calls: first call,
then at most once every 60 seconds (`RefreshInterval`), under a 30-second bound
(`RefreshBound`), reusing `CodeGraphProvisioner` and its cross-process lock with a **zero** wait
so a tool call never blocks on the provisioner's 600-second index timeout.

- **A busy lock is a note, not a failure.** Another process refreshing means a worker's
  `doctor --ensure` or the CodeGraph daemon got there first: one `note:` line above the body, and
  the answer proceeds.
- **No sync before a look for CodeGraph's lock file.** While `.codegraph/codegraph.lock` exists
  the refresh waits 1, 5, then 30 seconds (`CodeGraphIndexRules.LockFileWaits`), looking again
  after each. Still there after 36 seconds: no sync, and the failure block names the file, its
  PID and the fix. That verdict is not cached. This is the owner's rule; do not shorten it.
- **A sync that loses the race is busy.** A `sync` that fails only because the lock was taken
  after the look (`CodeGraphIndexRules.IsIndexLockHeld`) is retried twice, 0.3 and 0.7 seconds
  apart, then answered with a `note:` line. CodeGraph gives no exit code for it, so the rule
  matches the message; re-check it when CodeGraph is upgraded.
- **A real failure fails the tool.** `CodeGraphGate.Blocking` returns `STATUS: TOOL_FAILURE` with
  `tool:`, `reason:` and `fix:` lines, and nothing else, under the default stop rule; under
  `stop-on-tool-failure: false` the same detail arrives as the `warning:` advisory instead. The
  token is a whole line so a passing mention cannot satisfy a caller that routes on it.
- **Two tools answer anyway, deliberately.** `docs_get_source_repository_and_revision` always
  answers so a failure can be diagnosed, and `docs_detect_drift_between_documents_and_code` answers
  with the failure because its verdict is the failure report. The two plan lifecycle tools read no
  code join and skip the gate, and the tooling-check tool skips it because it is the repair. The other six go through `CheckCodeGraph` and return the block.
- **Where it applies.** Only where the bound repository lists `codegraph` under
  `mcp.required-servers` (`McpConfig.DeclaresCodeGraph`). A host that never declared it takes no
  lock and reports nothing. Settings are read at each refresh, so an edit needs no restart.
- **`--no-codegraph-refresh` disables it.** `doctor --check` starts the server with that flag,
  because `--check` promises it never runs `init` or `index` and its probe makes a real docs call.
- **The schedule is opt-in at the tools level.** A `DocsTools` constructed without one answers
  from the documents on disk and consults no CodeGraph. The schedule is a gate as much as a
  refresh, and a CI runner has no index to satisfy one, so a test that builds the tools directly
  must not inherit it. The composition roots pass it explicitly.
- **Nothing reaches stdout.** The refresh runs through `ProcessRunner`, which captures both
  streams. A log or a child's output on stdout corrupts the transport.

The rule and its alternatives are [ADR 0062](../../docs/adr/0062-the-docs-server-refreshes-codegraph-and-fails-its-tools.md).

## Documented behaviour

The tool contract, client wiring, and troubleshooting live in
[`docs/docgraph/mcp-runbook.md`](../../docs/docgraph/mcp-runbook.md). Changing a tool name,
parameter, default, or cap means updating that page in the same change.
