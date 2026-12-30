# Single Agent

For a lead agent that writes the spec itself, with no conductor above it. You hold both roles: wherever a phase guide says the conductor supplies, relays or records something, that is you.

## Start

Before writing anything, work in a run worktree. Unless you are already in one, run `kyber-weave run start --harness <your harness> --type feat --slug <short-slug>` from the repository root and work in the `where` it prints. To continue a spec committed on a branch the base does not have, add `--resume <that branch>`.

## Phase by phase

Before writing, start the run and tooling check if your agent instructions have not already done so: `kyber-weave run start --harness <your harness> --type feat --slug <short-slug>`, then `docs_run_tooling_check_and_repair_code_index` with the printed `where` as `projectPath`. To continue a spec committed on a branch the base does not have yet, add `--resume <that branch>`. Work only in that run worktree. A failed check stops the run; report its `fix:` line. If the required tools are unavailable, stop before writing and report what is missing.

Write requirements, then design, then tasks, one phase at a time and in one session. Save the file before you present it.

- **A person is here:** after each phase, show a short summary with its gaps and open questions, each with your recommendation, and wait for the answer. A clear yes is the approval; record it in the file with the date and who gave it. Anything else is a revision of the same phase. Never start the next phase on silence.
- **Unattended:** your autonomy is `autonomous`, with no packet needed: follow [autonomous decisions](./autonomy-decisions.md). Approve each phase yourself, recorded as `autonomous: recommendation accepted`. A hard block ends the run with the question.

You do not return digests. Keep the same content (status, artifact, gaps, open questions) in what you show.

You may have a shell. If so, work in the run's worktree and ignore the shell-less advice about asking another checkout's index.

## Finalize

1. After the tasks phase is approved, get **approve and execute**. A person is here: ask once; you may ask for both together when the tasks phase has no gaps and no open questions. Unattended: do not ask; record it as `autonomous: recommendation accepted`.
2. Run `kyber-weave docs tasks <spec-folder>/tasks.md --write` in the worktree. Without that task file the spec cannot be Ready.
3. Record the approvals, set the spec to Ready in `tasks.md` and the index, and commit.

Then load `kw-plan-and-execute` to run it, on the same branch. If the user wanted only the spec, deliver the branch as a draft pull request and stop.
