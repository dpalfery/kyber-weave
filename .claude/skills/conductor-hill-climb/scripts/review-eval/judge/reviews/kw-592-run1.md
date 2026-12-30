# Code review

**Eight findings:** a review can discard concurrent edits, and several paths either skip required indexing or misreport its result.

## FAILURES

- **Critical — `src/KyberWeave.Core/Doctor/CodeGraphProvisioner.cs:239`**: If initialization or a sync repair overlaps another user editing a previously clean tracked file, `RestoreWritten` treats that edit as CodeGraph’s and runs `git restore --staged --worktree`. Review gates now invoke this path automatically, so a review can erase another user’s work.
- **Major — `src/KyberWeave.Core/Doctor/WorktreeIndexGuard.cs:58`**: A governed repository using the supported root-level `kyber-weave.yml` is classified as `NotGoverned`. `DocsEnabled` only looks under `.kyber-weave/`, so run start and review gates silently skip its index.
- **Major — `src/KyberWeave.Cli/Commands/Review/ReviewGatesCommand.cs:145`**: A review pointed at a subdirectory normally returns before reaching this root resolution. Configuration is loaded from the subdirectory at line 89; with no local config, it reports no gates and skips indexing, despite the stated subdirectory support.
- **Major — `src/KyberWeave.Core/Doctor/WorktreeIndexGuard.cs:62`**: Calling `CodeGraphProvisioner` directly bypasses the doctor’s home-directory refusal. A governed Git checkout rooted at the user’s home can therefore cause run start or review gates to index the home directory.
- **Major — `products/kyber-squad/agents/code-reviewer.md:53`**: With `stop-on-tool-failure: false`, `doctor --ensure` turns failed checks into warnings and exits zero. The instruction only treats a non-zero exit as an unavailable index, so the council can omit the coverage gap and dispatch seats without the warning.
- **Minor — `src/KyberWeave.Core/Doctor/WorktreeIndexGuard.cs:61`**: A worktree containing a tracked `.codegraph/.gitignore` has a directory but no initialized index. The provisioner falls back from `sync` to `init`, yet `Created` is false, so callers incorrectly report `ready` or “synced.”
- **Minor — `src/KyberWeave.Cli/Commands/Run/RunStartCommand.cs:440`**: The repair command interpolates the tree path without shell quoting. A path containing spaces cannot be copied and run as printed. The review-gate hint has the same problem at `ReviewGatesCommand.cs:431`.

## VIOLATIONS

- **Major — `products/kyber-squad/skills/pr-review-fix-comments/SKILL.md:90`**: This and the other two changed review-fix skills require `doctor --ensure` in every worktree and stop on failure. The doctor itself does not skip ungoverned repositories; a missing CodeGraph binary therefore blocks fixes there, contrary to ADR 0061’s explicit no-governed-docs exception.
- **Minor — `products/kyber-squad/agents/review-lens.md:39`**: The new fallback line must precede an attestation, but refutation responses must contain only `REFUTED` or `SUPPORTED` and have no attestation. A refutation that falls back to direct reads cannot satisfy both instructions or consistently report the coverage gap.

## CHECKED

| Case | Result |
|---|---|
| New worktree is indexed in its own directory | holds — `RunStartCommand.cs:337` |
| Existing index is synced before run start | holds — `CodeGraphProvisioner.cs:223` |
| Index failure stops a strict editing run | holds — `RunStartCommand.cs:351` |
| Opted-out editing run reports a warning | holds — `RunStartCommand.cs:357` |
| JSON reports the index state | holds — `RunStartCommand.cs:372` |
| Initialization or repair preserves concurrent edits | **BROKEN** — `CodeGraphProvisioner.cs:239` |
| Successful sync preserves concurrent edits | holds — `CodeGraphProvisioner.cs:226` |
| Legacy governed configuration is recognized | **BROKEN** — `WorktreeIndexGuard.cs:58` |
| Subdirectory review reaches root indexing | **BROKEN** — `ReviewGatesCommand.cs:89,108,145` |
| Review continues when indexing fails | holds — `ReviewGatesCommand.cs:152,425` |
| Home-directory refusal applies to the new guard | **BROKEN** — `WorktreeIndexGuard.cs:62` |
| Empty index directory is reported as created after initialization | **BROKEN** — `WorktreeIndexGuard.cs:61,73` |
| Repair hint works for paths with spaces | **BROKEN** — `RunStartCommand.cs:440` |
| Council records opted-out index failures | **BROKEN** — `code-reviewer.md:53` |
| Council packets name the reviewed tree | holds — `code-reviewer.md:53` |
| Lens fallback is compatible with refutation output | **BROKEN** — `review-lens.md:39,120` |
| Triage fallback is reported for ordinary seat output | holds — `review-triage.md:36,126` |
| Review-fix skills skip the check for ungoverned repositories | **BROKEN** — `pr-review-fix-comments/SKILL.md:90` |
| Doctor timeout defaults remain unchanged | holds — `DoctorSettings.cs:10,36` |
| Rule reference describes warning-and-continue behavior | holds — `docs/ci-pipelines/rule-reference.md:235` |
| Architecture describes the read-only review exception | holds — `docs/code-review/architecture.md:644` |
| Run-start documentation exposes the index field | holds — `docs/cli-command-surface.md:411` |
| Migration record includes the new council behavior | holds — `products/kyber-squad/migration/code-reviewer.md:29` |

Builds and tests could not be run in this read-only review.
