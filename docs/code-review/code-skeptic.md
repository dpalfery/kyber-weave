---
id: code-review/code-skeptic
title: Code Skeptic
doc-type: reference
status: current
component: ReviewCouncil
owner: dpalfery
last-reviewed: 2027-01-02
code-refs:
  - ISkepticReviewService
  - ISkepticFactCollector
  - IReviewRuleChecker
  - IDeliberateMistakeRunner
  - ISourceIndex
  - ITestProofService
---

# Code Skeptic

A review of a finished change in which code does everything that code can do, and models only judge.

Two rules decide every question about its design:

1. **What code can check, code checks.** A model is asked only for judgment, and for what no tool can do.
2. **Architecture, clean code and readability count as much as bugs.**

## Two tiers

| Tier | Reviewer | Use it |
|---|---|---|
| First | `kw-code-skeptic` | On every change. One cheap look that finds the obvious bugs. |
| Second | `kw-code-skeptic-v3`, described here | After those are fixed, when the change deserves a thorough look. |

Both run on a developer's machine when someone asks for them. Neither is part of CI, and neither is the
[review council](README.md).

## What you give it

- **The code**, checked out, and the base branch it goes to.
- **The intent**: what the change was asked to do. It is the text of the issue, the linked user story, the plan or the
  formal spec. The command does not fetch a link or a number, so pass the text or a file that holds it. When nobody wrote
  it down, say so with `--no-intent`: the review goes on, and its report says that nobody checked the change against a
  request.
- **Proof that the tests pass**, when the project has tests. Make it with `review test-proof`. A project without tests is
  reviewed without it, and the report says so.

```bash
kyber-weave review test-proof . --base main
kyber-weave review skeptic start . --base main --intent issue-414.md
```

An agent runs it through the `kw-code-skeptic-v3` skill, which starts the workers and goes on until there is a report.

## How a review runs

```mermaid
flowchart TD
    Start["review skeptic start"] --> Proof{"Tests proven on<br/>exactly this code?"}
    Proof -- "no" --> Blocked["STATUS: BLOCKED<br/>no model ran"]
    Proof -- "yes, or no tests" --> Free["Code checks: rules, sizes, repeated code,<br/>untested lines, unnoticed mistakes"]
    Free --> Read["Workers read: promises, code,<br/>tests, documents"]
    Read --> Next1["review skeptic next<br/>checks each proof"]
    Next1 --> Settle["Workers settle what is serious,<br/>unproven or repeated"]
    Settle --> Next2["review skeptic next"]
    Next2 --> Prove["A worker writes scripts for serious bugs;<br/>they run in a sandbox"]
    Prove --> Report["Report"]
    Next2 --> Report
```

`start` and `next` write the assignments and read the answers. Each prints a `start:` line for every worker and the
command that comes after them, until the report is there. An answer that leaves something out is asked for once more, and
what is still missing then makes the review `INCOMPLETE`. A change to the code while the review runs stops it.

## What code checks

| Check | Command | What it finds |
|---|---|---|
| Structure rules | `review rules` | A file, type, reference or call in a place where the project's own rules forbid it |
| Repeated code | `review skeptic check` | A new method that looks like one that exists, and four or more new lines that also stand in another method, for a worker to judge |
| Long parameter lists | `review skeptic check` | Eight or more parameters, and more than before the change. A C# record is data and does not count |
| Large methods | `review skeptic check` | A new method with more than 100 lines of code or 10 branches. An older one that grew is a note |
| Typed-in numbers | `review skeptic check` | A number that a constant in the same language already holds, when this code can reach it |
| No test at all | `review skeptic check` | 30 or more new lines of product code and no test touched, when nobody measured which lines the tests run |
| Looks wrong | `review skeptic check` | An error dropped without a word, a reported value that never changes, the same thing read twice in a row, for a worker to judge |
| Untested lines | `review skeptic check` | Changed lines that no test ran |
| Deliberate mistakes | `review test-proof` | Small mistakes made in the changed lines, in a copy of the project, that no test notices |
| Named mistakes | `review skeptic next` | Whether a test notices the mistake that a worker named |
| The project's own tools | `review skeptic check` | New results of the linters and analyzers that the project lists, such as its compiler, ESLint or ReSharper |
| Questions per method | `review skeptic start` | Nothing by itself: it chooses what a worker must answer about each changed method |

`review skeptic check` runs all of them and prints the report without any model. It costs nothing.

Each check of sizes, numbers and missing tests gives one Minor finding with a list, never one finding for each place. They
compare with the code before the change, also when the change moved or renamed a method. They were tried on 30 merged changes
of this repository that nobody had looked at while building them: half of the changes got no finding, and the most was three.
A change that only takes a large method apart gets long parameter lists reported, which is the price it paid.

What works in which language today:

| Check | C# | Swift, TypeScript, React, Rust |
|---|---|---|
| Rules about folders and file names | yes | yes |
| Rules about types, imports, uses and texts | yes, with the C# parser | yes, through the code index (`codegraph init`, then `codegraph sync`) |
| Rule about optional services | yes | no |
| Parameter lists, lines of a method, typed-in numbers, repeated lines, no test at all | yes | yes, the first two through the code index |
| Branches of a method, a value that never changes | yes | no |
| A dropped error, the same thing read twice | yes | yes, through the code index |
| Proof that the tests passed | yes | yes: `swift test`, vitest, jest, Playwright and `cargo test` |
| Methods that look alike, untested lines, deliberate and named mistakes | yes | no |
| Questions per method | yes, with the C# parser | yes, through the code index, which finds the methods |

A file the index has not seen as it is now is named in the report as not checked. It never looks like a pass.
These rules are tried with CodeGraph 1.6.7. An index they cannot read is reported the same way.

### Questions per method

A reader who is asked for bugs stops after the first good ones. In the trials, most missed bugs were an unusual input to a
method that a worker had read. So code looks at what each changed method uses, and the worker must answer the questions that fit.
One question can have several answers, one for each problem:

| Question | Asked when the method |
|---|---|
| **a** One part of the input is missing, null or of another type | reads JSON or takes a text apart |
| **b** The input is empty, blank or not there | takes one of several items, or checks for nothing |
| **c** More arrives than the limit allows | cuts a list or a text |
| **d** A call throws something that nobody catches | touches files, programs or the network, throws, or catches |
| **e** The same slow work is done twice, or once for each item | waits more than once, or inside a loop |
| **f** Another letter case, a duplicate or another separator | compares or collects names |
| **g** A JSON field that no recorded answer holds | reads such a field |
| **h** One of the ways out breaks the promise in the comment | has a comment and three or more ways out |
| **i** An error is dropped, and nobody learns of it | catches an error and does nothing with it, and no comment says why |
| **j** A reported value never changes | fills in `0` or `null`, and nothing in the file ever gives it another value |
| **k** The same thing is read twice, and the answers can differ | makes the same call to read something twice within five lines |
| **m** A place that uses the result still counts on the old way | fits none of the questions above |

Questions **i**, **j** and **k** name the lines that code found. Without workers, the report lists them under **LOOKS WRONG**.

Each question needs an answer: what handles it, why it cannot happen, or what goes wrong. Code checks that the place exists
and asks once more for what is missing. Every changed method gets at least one question, however large the change is. Files
are divided so that a worker gets about 50,000 characters of changed code and 40 questions at most, and a larger change gets
more workers. Only a single part of a file with more questions than that stays with one worker.

### The project's own tools

Any linter that writes a SARIF report can take part. A project lists it under
[`review.skeptic.tools`](../configuration.md#analysis-tools), with the rules that matter to it. Code runs the tool on the code
before and after the change and drops everything that was there before, also when it moved to another line or a renamed file.

New results of a listed rule give one Minor finding per rule. All others are one line in the notes, because such a tool can have
many opinions: on one change of this repository ReSharper had 47 new results, and none was worth a finding. Nothing runs by default.

### Structure rules

A project writes its rules in `.kyber-weave/review-rules.json`; the `kw-review-rules` skill helps and lists the fields. An
accepted breach is listed by name with a reason. Only breaches that a change adds fail it; `--all` lists the old ones too.

Rules are also made from what the project wrote down for people: `REVIEW.md`, its standards and its rules. The setting
[`review.skeptic.rule-sources`](../configuration.md#reviewskeptic) names the files and folders, so a project with other
folder names lists its own.

1. **Only what changed is read.** `.kyber-weave/review-rules.generated.json` holds a fingerprint of every source file. A
   worker reads the files that are new or changed, and the other rules stay as they are.
2. **Code checks the answer.** Every rule quotes the sentences it comes from, and they must be in the files. A rule that
   covers no file is refused.
3. **One thing is forbidden by one rule.** A statement that stands in three files is one rule with three sources. Code
   compares what the rules forbid and in which files, not their words: when a rule that is at least as serious already
   checks all of it, only the source is added. A rule that a person wrote always stands. When two rules overlap only in
   part, both stay, and a place that breaks both is reported once.
4. **A person accepts it.** The report shows each new rule with the places in today's code that break it. Commit the file to
   accept. Until then a breach of a new rule is a note and never fails anything.

A rule goes when its last source is gone. A sentence that needs judgment stays with the workers. With `--pull-request` the
sources and the rules are those of the base branch, and no rules are made. Rule-making counts towards the token limit and
comes last, so a very large change can leave it out. The report says so.

### Proof that the tests passed

`review test-proof` runs the project's tests and keeps a receipt with a fingerprint of the code: the commit, the changed
files and the files git does not know. Any edit afterwards makes the receipt worthless. A run without a single test, or
with one that failed, is no proof. Then the review stops before any model runs and shows the command.

### Mistakes that a worker names

A worker that finds a gap in the tests names a mistake that no test would notice, as
`` `code as it is now` => `code with the mistake` ``. Code makes that mistake in a copy and runs the unit tests. When a test
fails, the report is dropped. When none does, the report is proven. Such a report keeps the place of the code and is never
joined with another one, because its mistake decides about it alone. When the worker wrote the code before the change first,
the mistake is to go back to that code.
Without `deliberate-mistakes`, with `--pull-request`, or for a mistake that cannot be made or does not compile, the report
stays as the worker wrote it. At most 24 are tried in one review.

## What counts as proven

Each finding has a kind, and each kind has its own proof. Code checks what it can about a proof: that the place exists, that
a quoted rule is written down word for word, that the second place is named. A worker that did not report the finding
judges the rest when it is serious.

| Kind | Proof |
|---|---|
| bug | The input or state and the wrong result, or a script that showed it |
| security | Who can reach it, and what they gain |
| promise | The words of what was asked and the input that shows the change doing something else, or the input that shows something nobody asked for |
| structure | The written rule, word for word, and the line that breaks it |
| repeated | Both places, and the job they share |
| clarity | What was counted, and the next change it makes harder |
| tests | The mistake in the code that no test notices, tried on the tests when it can be made |
| documents | Both places that disagree |

What nobody proved is not thrown away. It comes last, under **OPINIONS**, and never decides the result. What was shown to be
wrong is listed under **DROPPED** with the reason.

Without a written rule, a point about architecture rests on best practice. It is Minor at most and names its source.

## Severity

| Severity | Meaning |
|---|---|
| Critical | Lost or wrong data, a security hole, or a crash in normal use |
| Major | A wrong result in a less common case, a broken promise, a broken written structure rule, or a large slowdown |
| Minor | A real gap with a small effect, also when it only costs speed; a missing test |
| Nitpick | Style only |

A project chooses the lowest severity it wants with `minimum-severity`. Checks that can only find less are not run, so a
higher setting is also cheaper and faster.

## Scripts

A worker may write a short script in C#, Python or JavaScript to show a serious bug. The command runs it in the sandbox of the operating system
(`sandbox-exec` on macOS, `bwrap` on Linux): no network, no secrets from the environment, and a copy of the code instead of the
code. Of the disk it can read that copy, the installed programs and their libraries, and the downloaded packages. The rest is
hidden, such as the home folder, shared folders and other disks. Files that a link leads to are not in the copy. A script that
ends with an error, or prints more than 256 KB, decides nothing. Without such a sandbox no script runs, and the report says so.
Both are tested against the real system, with Python and C# scripts.

## Code from someone else

Pass `--pull-request` for a change whose code may not run on this machine. The rules, settings and instructions then come
from the base branch, no test, script or analysis tool runs, and a change to the rules is named in the report.

## What it costs

`max-tokens` is held before the first worker starts. The command does not run the model itself, so it cannot count tokens while
they are spent. It estimates them from the size of the assignments: 30 tokens for each character, the average of three whole
reviews. Single reviews used 24 to 39, so a review can end up 30% above the limit. One number covers input and output.

Most of these tokens are cheap, because a worker sends everything it has read again with every step. Of the 19.5 million tokens
in those three reviews, 92% were such repeated input, 7% were new input and 1% was output. With GPT-6.1 Terra a million tokens
cost about $0.19 on average, so a review that uses the whole default limit costs about $1.50.

A changed data file, such as JSON, YAML or CSV, is not read when more than 50,000 characters of it changed. The report names it.

What does not fit is left out, the least important part first, and the report then starts with `INCOMPLETE` and names it. When
not even the first assignment fits, no worker starts, and the report holds what code found. Every setting is in
[configuration](../configuration.md#reviewskeptic).

## What the workers can look up

Workers have no shell. They read and search files, and ask the docs server nine narrow questions. Workers asked for the last
three themselves:

- `code_list_ways_out_of_method`: every way a method can end, next to what its comment promises
- `code_compare_json_fields_with_recordings`: JSON fields that code reads and the real program never sent
- `code_list_every_mention_of_name`: every line with a name, also the ones the caller list leaves out

The docs server counts each call, and the report says which lookups were used and which ones nobody used. This prints the
count over all reviews on this machine:

```bash
kyber-weave review skeptic tools
```

The counts are in `~/.kyber-weave/skeptic-reviews/`, one file for each review, and hold the time, the tool and whether it
answered. They are deleted after 180 days. A lookup belongs to the newest review under way in that checkout, so a question that
someone else asks there at the same time counts too.

## Checks a tool could do

Every worker ends with one line about what it had to do by hand. The report lists them. One that comes up in two reviews is
worth building, and one review after another there is less for a model to do.

## Related

- [Commands](../cli-command-surface.md#review--the-deterministic-review-half)
- [Rule ids](../ci-pipelines/rule-reference.md#structure-rules-and-the-skeptic--review-rules-review-skeptic)
- [Review council](README.md)
