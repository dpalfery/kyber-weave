# Task files at closeout

A task file is the machine-written file that holds one ready-made prompt per task: `<plan>.tasks.yml` beside a plan, `<spec-folder>/tasks.yml` in a specification folder. Follow this page for a specification closeout, and for a plan closeout unless the plan's frontmatter says `task-file: none`.

## Commands it adds

These two join the closed list in your `## Commands you run`:

- `git rm` of a specification's `<spec-folder>/tasks.yml` in the same commit that archives it, so the file never reaches the main branch. Nothing durable is lost: the archived artifact keeps its decisions, tasks and test contract.
- `kyber-weave docs tasks <plan> --write`: only when `kyber-weave docs validate .` names `KW-DOC-TASKS-002` or `-003` after you corrected a task's files or text in the plan. It rewrites the plan's task file from the plan; commit it with the plan. Never run it for any other reason, and never for a task file you did not make stale.

## Plan closeout

- After step 6's `docs validate .`: if the corrections you made to the plan's tasks left its task file stale, run `docs tasks <plan> --write` and validate again, so the conductor has nothing to fix by hand.
- Your closeout commit includes the task file with the plan.
- The archive removes the plan's task file; never remove it by hand. Until the archive runs, the task file fails `--merge-ready`, as the open plan does.

## Specification closeout

In step 5, remove `<spec-folder>/tasks.yml` with `git rm` before the `git mv`, so the archived folder never carries one.
