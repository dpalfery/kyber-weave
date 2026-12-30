# Arbiter change review

**Five findings:** background returns can be misattributed, duplicated or lost, and saved prompts can be exposed to other local users.

## FAILURES

- **Critical — `src/KyberWeave.Application/Arbiter/Hooks/Adapters/ClaudeHookAdapter.cs:374`:** When a launch’s call ID has no matching pre-event, `TrackBackgroundDispatch` falls back to a prompt digest (`ArbiterHookDecisionEngine.cs:272`). Another open dispatch with the same stripped prompt can be claimed, so its files are released and its task can be marked complete by the wrong worker. The plan requires no record for an unmatched call ID.
- **Major — `ClaudeHookAdapter.cs:412–413, 493`:** If `completed` arrives before the hand-back, the first return is hashed as raw JSON and the second as message text. Their digests differ, so both are recorded against the same dispatch and the return rules run twice.
- **Major — `ClaudeHookAdapter.cs:374`:** If a fast worker stops before its launch event is processed, name-based recovery can close its pre-event. `TrackBackgroundDispatch` then treats that recovered row as an ordinary pairing (`ArbiterHookDecisionEngine.cs:261`) and cannot save the launch. The later hand-back remains unpaired, so its completion markers are lost.
- **Major — `ClaudeHookAdapter.cs:493`:** If the user override is malformed during a hand-back, `Decide` returns a warning without recording a ledger row, but `DecideBackgroundReturn` still saves the response digest (`ArbiterHookDecisionEngine.cs:336, 589`). A retry is suppressed as already recorded; stop recovery cannot restore the report’s completion markers.

## VIOLATIONS

- **Major — `ClaudeHookAdapter.cs:374–381`:** Launch tracking now persists the full Claude prompt. `FileBackgroundDispatchStore.cs:29–33` writes it with ordinary filesystem permissions; on a shared Unix workspace with an accessible parent and a typical `022` umask, other local users can read prompt contents, including secrets.

## CHECKED

Paths below are relative to `src/KyberWeave.Application/Arbiter/` unless otherwise shown.

- **holds** — Endpoint and origin comparison trims both sides: `ArbiterInstallService.cs:649`.
- **holds** — Both key-resolution overloads normalize the endpoint: `ArbiterKeyService.cs:24, 35`.
- **holds** — Error display copies a bounded prefix: `ArbiterUserSettings.cs:148–155`.
- **holds** — Claude stop forwards the agent ID: `Hooks/Adapters/ClaudeHookAdapter.cs:184`.
- **BROKEN** — An unmatched launch ID must not claim another dispatch: `Hooks/ArbiterHookDecisionEngine.cs:270–274`.
- **BROKEN** — A stop before launch processing must not prevent later pairing: `Hooks/ArbiterHookDecisionEngine.cs:261–275`.
- **BROKEN** — Saved prompts must remain private on shared hosts: `Hooks/Adapters/ClaudeHookAdapter.cs:374–381`; `src/KyberWeave.Data/Hooks/Arbiter/FileBackgroundDispatchStore.cs:29–33`.
- **BROKEN** — A completed return followed by its hand-back must produce one row: `Hooks/Adapters/ClaudeHookAdapter.cs:412–413, 493`.
- **BROKEN** — A failed decision must not mark its return as recorded: `Hooks/ArbiterHookDecisionEngine.cs:334–336, 589`.
- **holds** — A hand-back without a saved record logs the lookup and uses the unpaired path: `Hooks/Adapters/ClaudeHookAdapter.cs:495–500`.
- **holds** — A followed hand-back uses the saved dispatch’s caller, target and prompt: `Hooks/ArbiterHookDecisionEngine.cs:330–333`.
- **holds** — Copilot stop forwards the agent ID: `Hooks/Adapters/CopilotHookAdapter.cs:278`.
- **holds** — Saved-dispatch lookup uses session and agent IDs: `Hooks/ArbiterHookDecisionEngine.cs:290–296`.
- **holds** — Background return rows receive the dispatch session: `Hooks/ArbiterHookDecisionEngine.cs:330–333`.
- **holds** — Exact-agent recovery checks the pre-event’s session, harness, age and pairing: `Hooks/ArbiterHookDecisionEngine.cs:399–417`.
- **holds** — Recovery retains the bounded append: `Hooks/ArbiterHookDecisionEngine.cs:493–527`.
- **holds** — The new lookup and recovery parameters are declared in `src/KyberWeave.Contracts/Arbiter/IBackgroundDispatchEngine.cs:26` and `ILostReturnRecovery.cs:34`.
- **BROKEN** — The archived plan’s completion claim does not hold for the cases above: `docs/archive/plans/2026-11-23-claude-background-returns-pair-through-saved-store.md:82, 129`.
- **holds** — The archive index links the plan and harvested sections: `docs/archive/plans/README.md:24`.

Builds and tests could not be run in this read-only review.
