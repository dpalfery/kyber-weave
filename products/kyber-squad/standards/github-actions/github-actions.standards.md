---
id: standards/github-actions
title: github-actions coding standard
doc-type: coding-standard
status: draft
technology: github-actions
owner: unassigned
last-reviewed: 2026-11-22
---

# github-actions coding standard

How CI workflows are written in this repository. Agents and skills resolve this document as
`<github-actions-coding-standard>`.


When this standard is in `status: current`, it is the rule for this technology in this
repository. Portable agents ship no built-in default to fall back on. While it is in
`status: draft` it is a proposal, but a worker never stops for it: it uses the draft as the
best available guidance and names the draft standard it relied on in one line of its report.

> Template. Set `owner` to a row in `catalog.md`, review the decisions below, and promote
> `status` to `current`.

## Naming and layout

### Structure

- One workflow per concern — validate, release, publish — rather than one file with a matrix
  of conditionals.
- Shared sequences become reusable workflows or composite actions. A block copied into three
  workflows will be fixed in one of them.
- `concurrency` with `cancel-in-progress` on pull-request workflows, so a force-push does not
  leave two runs racing.
- Independent jobs run in parallel; a `needs:` that is not a real dependency is wall-clock
  time spent for nothing.

## Coding standards

### Speed

Cache dependencies with a key that includes the lockfile hash. A cache that never invalidates
is worse than none — it hides a broken restore behind a stale hit.

### Determinism

Pin the runner image, the language version, and the tool versions. `latest` in CI means the
build that passes today fails on a morning nobody changed anything.

Jobs run on a Linux runner unless the job needs another OS — Windows for a MAUI publish, macOS
for iOS signing — and say why when they do.

## Testing

_Nothing specific yet._

## Commands

### Gates

The checks that must pass are required in branch protection, not merely present in the file. A
gate that can be skipped by merging anyway is documentation, not a gate.

Failing steps fail the job: no `continue-on-error` to make a red workflow green, and no
disabled test without a linked issue and a date.

- Pull-request workflows trigger on `pull_request` and run the tests and linters.
- A declared coverage or quality threshold fails the build when it is missed.
- An AI review bot's API key is a secret like any other, the bot runs without elevated
  privileges, and its output is structured (JSON) so a gate can read it.

### Deployment

- **Build and deploy are separate jobs.** Build and test in one job; deploy depends on it and
  runs only when it passed. Every path from a push to production goes through a test gate.
- **Deploy secrets live in environment secrets**, not repository secrets, so they scope to the
  environment that uses them. Mask any computed secret-like value with `::add-mask::`.
- **Cloud sign-in is federated.** Authenticate to Azure with `azure/login` using OIDC
  (`client-id`, `tenant-id`, `subscription-id`); push container images to the registry with the
  same federated identity rather than a username and password.
- **Production requires a named reviewer** in the GitHub environment's protection rules.
- **Deploy jobs take a `concurrency` group per environment** without `cancel-in-progress`, so
  two deployments to one environment never interleave and neither is abandoned half-applied.
- **A deploy job is safe to re-run** against the same environment.
- **Container images are multi-stage builds.**
- **Test results and build artifacts are uploaded** with an explicit `retention-days`; .NET test
  steps log with `--logger trx` so the results can be published.

### Build diagnostics

- **Every MSBuild-based step in CI captures a binary log.** Add `/bl:{}` to `dotnet build`,
  `test` and `publish` (.NET 8 SDK or MSBuild 17.8+); the `{}` makes the file name unique so
  parallel jobs never overwrite each other. On a `pwsh` runner write `-bl:{{}}`. On an older
  SDK there is no `{}`: use an explicit name that differs per step and matrix leg, such as
  `/bl:${{ github.job }}-${{ strategy.job-index }}-build.binlog` for the build step and
  `/bl:${{ github.job }}-${{ strategy.job-index }}-test.binlog` for the test step.
- **Upload binlogs on failure** with `if: failure()` and `actions/upload-artifact`, a
  `**/*.binlog` path, a name that includes `github.run_id`, and an explicit `retention-days`.
  A failed CI build with no binlog can only be diagnosed by guessing.
- **A clean step keeps binlogs**: `git clean -fdx -e "*.binlog"`.
- Do not turn on `-v:diagnostic` as the default. It writes 10-50 MB per project; the binlog
  plus a replay is cheaper.
- **Several `dotnet` commands in one job** share a warm MSBuild Server: set
  `DOTNET_CLI_USE_MSBUILD_SERVER=1`. It is opt-in before the .NET 11 SDK, and gains little in
  a job that runs one command.

### Diagnosing a failed .NET build

1. Download the uploaded binlog artifact.
2. Query it with the binlog MCP server (`Microsoft.AITools.BinlogMcp`): `tools/list`, then the
   structured tools for errors, properties, items, targets and embedded project files. Read
   embedded sources through it; the original may not exist on the agent's disk. Never `cat`,
   `head` or `strings` a `.binlog`.
3. Without that server, replay it to text:

   ```bash
   dotnet msbuild build.binlog -noconlog \
     -fl  -flp:"v=diag;logfile=full.log;performancesummary" \
     -fl1 -flp1:"errorsonly;logfile=errors.log" \
     -fl2 -flp2:"warningsonly;logfile=warnings.log"
   grep -n "error " errors.log | head -30        # root error, ignore cascades
   grep -n "Target.*FAILED" full.log             # failing target
   grep "Time Elapsed" full.log | sort -t= -k2 -rn | head -20   # slowest targets
   ```

4. When a solution build fails deep in one project, build that project alone with
   `/bl:app.binlog` for a smaller log.
5. For a quick ad-hoc run with no binlog, write a diagnostic text log directly:
   `dotnet build -v:diagnostic -fl -flp:"logfile=build-diag.log;verbosity=diagnostic"`. It runs
   10–50 MB per project, so use it sparingly; a binlog and replay is cheaper when iterating.

| Symptom | Check |
|---|---|
| `MSB3644` reference assemblies not found | `TargetFramework` in binlog properties; workload installed on the runner |
| `NU1101` package not found | NuGet feed and the `nuget.config` embedded in the binlog |
| `CS0234` type not found | reference resolution order; the `PackageReference` items |
| `NETSDK1004` assets file not found | `dotnet restore` missing or run in the wrong directory |
| Passes locally, fails in CI | environment variables; local `global.json` against the CI SDK version |

## Security and data handling

### Supply chain

- **Third-party actions are pinned to a full commit SHA**, with the version in a trailing
  comment. A tag is mutable: the action you reviewed is not necessarily the action that runs.
  First-party `actions/*` may be pinned to a major tag if the repository says so here.
- **`permissions:` is declared explicitly**, at the workflow and narrowed per job. Start from
  `contents: read` and add what a job proves it needs.
- **Untrusted input never reaches a shell.** A PR title, branch name, or issue body
  interpolated into `run:` is a script injection — pass it through `env:` and quote the
  variable.
- `pull_request_target` and `workflow_run` run with the base repository's secrets. Do not
  check out and execute fork code in them.

### Secrets

Secrets come from the secrets store and are passed by `env:`, and none is written to an
artifact or included in a step summary. A workflow that needs to print a secret to debug it
needs a different debugging approach.

Prefer OIDC federation to a long-lived cloud credential stored as a secret.

## Done checklist

### Completion

A workflow is not proved by reading it. Three checks run before the change is reported done, and
none of them is optional because the file is "only YAML":

- **The linter is the build.** `actionlint .github/workflows/<file>.yml` — or the workflow linter
  this repository declares — parses the file, resolves expressions, and runs shellcheck over every
  `run:` block. A workflow that does not parse fails here the way a build fails, and it is the
  build you name in your report.
- **The format check is the repository's YAML formatter** — `npx prettier --check` where YAML is
  formatted with Prettier, `yamlfmt -lint` where it is formatted with that. A workflow file that
  neither formats is not exempt: say which one this repository uses here and run it.
- **The tests are the workflow's own commands, run by hand.** Every `dotnet test`, `npm test`,
  `cargo test` or linter a step invokes is a command you can run locally, filtered to what your
  change touches, exactly as the step runs it. Run those and put the result in the pull request.
  A workflow edit that changes a test command and was never exercised is untested, whatever the
  YAML says.

Executing the workflow itself — a dispatch on a scratch branch, or `act` where the repository
allows it — is the only evidence that the job graph runs; where the repository permits that, the
run's conclusion is what you cite.
