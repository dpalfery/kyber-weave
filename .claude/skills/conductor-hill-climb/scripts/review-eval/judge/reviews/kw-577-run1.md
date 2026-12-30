# Review: run-start and doctor changes

The change has eight findings, including a possible loss of concurrent edits and an unsafe shell command in a doctor remedy.

## FAILURES

- **Critical — `src/KyberWeave.Core/Doctor/CodeGraphProvisioner.cs:225`**: During the newly enabled initialization, another worker can edit a previously clean tracked file. `RestoreWritten` treats every newly dirty file as an index write and runs `git restore` on it, discarding that worker’s edits.
- **Major — `src/KyberWeave.Core/Doctor/CodeGraphProvisioner.cs:168`**: A documentation-server query calls `Provision`, which now runs `init` for an existing uninitialized `.codegraph/` folder without the tracked-file protection used by `--ensure`. Initialization can rewrite tracked files; the query leaves those changes behind.
- **Major — `src/KyberWeave.Core/Doctor/McpLiveProbe.cs:254`**: The suggested shell command puts the repository path inside double quotes without escaping shell substitutions. A repository directory named `repo-$(touch PWNED)` makes copying the remedy execute `touch PWNED`. The remedy at line 260 has the same problem.
- **Major — `src/KyberWeave.Cli/Commands/Run/RunStartCommand.cs:273`**: With `--resume origin/branch`, a local branch held in a worktree may differ from its remote. The command returns the local worktree, but reads completed tasks and alignment from `origin/branch` at lines 228 and 241. It can therefore report tasks as completed that are absent from the returned worktree.
- **Minor — `src/KyberWeave.Core/RunStart/RunStartRunner.cs:323`**: Git quotes worktree paths containing unusual characters. `WorktreeHolding` returns the quoted text literally; `Directory.Exists` then fails and resume attempts to add the already-checked-out branch instead of returning its worktree.
- **Major — `src/KyberWeave.Core/Doctor/CodeGraphProvisioner.cs:225`**: If the new `init` times out or fails and the subsequent `index` reports “not initialized,” the repair result replaces the actual initialization failure. Doctor tells the user to run `codegraph init .` again rather than reporting the timeout or other cause.
- **Minor — `src/KyberWeave.Core/Doctor/CodeGraphProvisioner.cs:517`**: Doctor accepts a repository path, but the new remedy is always `codegraph init .`. When doctor is launched outside that repository, copying it initializes the caller’s current directory instead.
- **Minor — `docs/docgraph/architecture.md:207`**: The architecture still says initialization runs **only** when `.codegraph/` is absent, contradicting the new fallback for an existing uninitialized folder.

## CHECKED

- When a local or remote branch exists, new run-start refuses it — **holds**, `RunStartCommand.cs:212`.
- When an ordinary existing worktree holds the resumed branch, run-start returns it — **holds**, `RunStartCommand.cs:273`.
- When the remote and held local branch differ, reported progress must describe the returned branch — **BROKEN**, `RunStartCommand.cs:228,273`.
- When Git quotes a worktree path, resume must decode it — **BROKEN**, `RunStartRunner.cs:323`.
- When a stamped folder already exists, allocation must choose the next suffix — **holds**, `RunStartRunner.cs:302`.
- When sync reports an uninitialized folder, both provisioning modes must try init — **holds**, `CodeGraphProvisioner.cs:168,182,225`.
- When a worker edits during initialization, ensure must preserve that edit — **BROKEN**, `CodeGraphProvisioner.cs:225,346`.
- When a documentation query triggers initialization, tracked files must remain protected — **BROKEN**, `CodeGraphProvisioner.cs:168`; `CodeGraphFreshness.cs:160`.
- When init fails, doctor must retain its cause — **BROKEN**, `CodeGraphProvisioner.cs:225–234`.
- When doctor targets another directory, its init remedy must target that repository — **BROKEN**, `CodeGraphProvisioner.cs:517`.
- When the server refuses an unconfigured root, doctor must identify it — **holds**, `McpLiveProbe.cs:247`.
- When a repository path contains shell substitution, a copied remedy must not execute it — **BROKEN**, `McpLiveProbe.cs:254,260`.
- When the handshake times out, doctor must suggest a larger budget — **holds**, `McpLiveProbe.cs:244,258`.
- When stderr is still draining after an early exit, the probe must wait only a bounded time — **holds**, `McpLiveProbe.cs:56,245`; `StdioSession.cs:114`.
- When provisioning behavior changes, its architecture description must agree — **BROKEN**, `docs/docgraph/architecture.md:207`.

Builds and tests were not run: this review was limited to reading files.
