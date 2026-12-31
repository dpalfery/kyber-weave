# Run a Finished Spec

A finished spec holds the requirements, the design and the task list a person already approved. Do not plan it again.

## Before you start

Read, in the spec's folder: `tasks.md`, then `requirements.md` for the text of each criterion, then the decisions, error handling and testing parts of `design.md`.

- **Status is not Ready:** do not run it. Go back to `kw-spec` to finish and approve it.
- **Run start printed `review-council: on` and the user asked for no review:** closeout would refuse without a reviewer's `APPROVE`. Before any task, tell the user and stop: they ask for the review, which runs before closeout, or run the spec with `conductor`.
- **An open question (`[NEEDS CLARIFICATION]`) blocks a task:** hold that task and everything that depends on it, run the rest, and tell the user which question holds what. Do not answer it by building something.
- **`tasks.yml` is missing or stale:** run `kyber-weave docs tasks <spec-folder>/tasks.md --write`.

## Run the tasks

- Every checkbox item is a task with its own entry in the task file; `###` headings only group. A dependency on a numbered parent means that task and all its sub-tasks. A ticked box is done.
- A parent checkbox that only groups, with no files of its own, stops `docs tasks`: go back to `kw-spec` to make it a heading.
- Follow the dependencies the task list states, not just its order. Tasks that touch the same file run one after the other.
- Do a task yourself or delegate it, as for any other work. A delegated task goes out as `KYBER-ARBITER: true` then `TASK: <id>`, because the task file already holds its prompt.
- Look up every criterion a task cites and work from its full text. Keep a measured criterion (a count, a limit, an amount) word for word, in the brief and in the test.
- Use the development mode the spec records. Without one, work test-first.
- A review task (`standard` mode has them) is step 5 applied to that work: reread its diff against its criteria yourself and record that as its evidence. Start no review agent or skill for it.
- Tick a task's box when its evidence exists, in the same commit.

## When the spec is wrong

A missing or contradictory requirement, or a design that cannot work, goes back to `kw-spec` for that phase. It needs approval again before the affected tasks continue. Moving between a spec and its run does not count as switching flow. Do not design around it in code, and do not start a second plan. Tasks it does not affect carry on.

## Finish

The last task in the list is the closeout, which belongs to `docs-dev`. Run it after every other task is done and the gates pass. Do not add a separate documentation step. If it refuses, fix what it names. Then deliver, with the spec's path in the pull request notes in place of a plan.
