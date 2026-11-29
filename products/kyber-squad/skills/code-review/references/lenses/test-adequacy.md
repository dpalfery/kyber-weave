# Lens: test-adequacy

## Applicability

Applies when the diff changes executable logic. Runs **after** the test and coverage gate, so
the coverage report is available as an input.

Skip for documentation-only changes. If the change has logic but the coverage gate did not
run or produced nothing, do not skip — report the absence, because "we do not know whether
this is tested" is the finding.

## What this lens owns

Whether the tests that exist would actually catch this change breaking. Not how many there
are, and not what percentage of lines they touch.

## What to look for

**Tests written by the implementer.** In test-first mode one worker writes a task's tests and
its code, so this lens is the only independent read of those tests. Read each added test as an
outsider: would it fail with the change reverted, does it assert behaviour rather than the
implementation written beside it, and which negative and edge cases of the behaviour does no
test exercise?

**The test that proves the fix.** For a bug fix, there must be a test that fails without the
change and passes with it. Read the test and ask whether it would genuinely have failed
against the old code. A test written after the fix, asserting the new behaviour without ever
having been red, proves that the code does what it does — which is not the same claim.

**Behaviour, not implementation.** Tests asserting on internal calls, private state, call
counts, or the exact shape of an intermediate value break when the code is refactored and
pass when the behaviour regresses. They are a maintenance cost carrying negative safety
value. Tests asserting on observable outcomes are the opposite.

**Coverage that is padding.** Tests over trivial accessors, generated code, or
constructor-assigns-field exist to move a percentage. Where the diff adds tests like these
alongside a coverage threshold, name it plainly: the threshold is being satisfied rather
than met.

**Uncovered branches that matter.** Read the coverage report against the diff, then use
judgement. An uncovered error path in payment handling is a finding; an uncovered
`ToString` override is not. Report the branch, what reaching it requires, and what happens if
it is wrong — not the percentage.

**Assertions that cannot fail.** A test with no assertion. An assertion against a value the
test itself computed the same way as the code. A comparison of something to itself. An
exception assertion so broad that any failure satisfies it, including the wrong one.

**Contract assertion rigor.** Enforce strict assertion rigor on contract and specification tests:
- Flag bare single-word `Assert.Contains` checks that match common keywords, identifiers, or boilerplate instead of testing unique full-phrase semantic contracts.
- Flag unguarded boolean `||` assertions where one branch matches unrelated text or masks missing invariant assertions.
- Flag non-contiguous `foreach` field checks over multi-line schemas that loop across lines without verifying contiguous schema structure and ordering; require contiguous multi-line schema assertions.

**Tests that depend on timing.** A test the change adds or edits that passes only when timing
goes its way is a `defect`: it waits with a sleep or a fixed timeout, races a timer, a debounce
or a network response, or reads the wall clock. A flaky gate either blocks the change for no
reason or lets a red test ship. Raise one finding per test and name the race. It is fixed only
when the test controls time and ordering (a fake clock, an awaited event, an intercepted
request, an explicit wait on a condition); a longer timeout or a retry does not fix it.

**Edge cases the change introduces.** New boundary, new branch, new failure mode — is each
exercised? This is where uncovered-branch analysis and correctness analysis meet, and it is
the most valuable thing this lens produces.

**Changed `.ts`, `.cs`, `.rs` and `.go` files.** For every changed `.ts`, `.cs`, `.rs` or `.go` file that holds logic, find
the test that exercises its behaviour and ask whether that test would fail if the change were
reverted. A test that only calls the code and asserts it did not throw does not count. Require
structural assertions: the returned value, the shape or fields of the result, the state left
behind, or the exact error raised. A changed file with no test that asserts on its output is a
finding, named by path.

**Coverage floor.** Report the measured figures against the floor the host declares under
`review.coverage`. State the gap; do not compute a verdict from it.

## What this lens must not report

- A raw coverage percentage as a finding in itself. The gate reports the number; you report
  what is unprotected and why it matters.
- Test naming, structure, or framework preferences.
- Requests for tests on code the change did not touch.
- Correctness defects in the production code — the correctness lens owns those, and you hand
  them over rather than drop them. Say what the code does today for each malformed input you name; when you cannot show it is refused, add one test-adequacy/out-of-scope finding naming correctness as the owner. Report the missing test as well.
- An assertion that can hold only when no other test or writer touches shared data (an exact count or delta over a shared database or fixture). When the missing check is about shared data, ask for the form the `change-scope` skill allows (rows the test creates, found by a unique marker, or a count that rose by at least what the test added); when no such form can prove it, it is a `PR note:`, never a fix.
