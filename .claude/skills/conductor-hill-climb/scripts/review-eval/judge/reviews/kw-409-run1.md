## FAILURES

- **Critical — `products/kyber-utilities/statusline/commandcode/statusbar.ts:151-160`**: A fresh session, or a turn without usage, is rendered as `0` input, output and cache rather than unobserved. Partial usage is likewise presented as a complete total.
- **Critical — `src/KyberWeave.Cli/Commands/Utilities/UtilitiesStatusLineActivationGuidance.cs:62`**: The suggested `cp` silently overwrites an existing `~/.commandcode/mods/kyber-statusline.ts`, losing user-owned content.
- **Major — `products/kyber-utilities/statusline/commandcode/statusbar.ts:247-252`**: If `cmd.state.set` throws during the asynchronous Git callback, `repaint()` rejects the discarded promise. The surrounding synchronous `try` cannot catch it; an unhandled rejection can terminate the host.
- **Major — `products/kyber-utilities/statusline/commandcode/statusbar.ts:84-86`**: Repository and model names are inserted without removing terminal controls. A user opening an attacker-named directory can inject escape sequences or newlines into the status row.
- **Major — `src/KyberWeave.Cli/Commands/Utilities/UtilitiesStatusLineActivationGuidance.cs:62`**: On a fresh installation without a `mods` directory, the prescribed copy fails; the guidance does not create it.
- **Major — `products/kyber-utilities/statusline/commandcode/statusbar.ts:212`**: `loadState(cmd)` runs outside the factory’s error handler. If `state.get` throws, factory initialization throws instead of clearing the stale segment and surviving.

## INCOMPLETE WORK

- **Minor — `tests/KyberWeave.Tests/UtilitiesStatusLineArtifactTests.cs:735-739`**: The poisoned-turn test searches *all* prior renders for `turn #3`; it passes even if the final render loses that turn. The hook-failure test at line 772 also never asserts the required clear.
- **Minor — `src/KyberWeave.Cli/Commands/Utilities/UtilitiesStatusLineSettings.cs:11`**: CLI help still lists three targets. `docs/cli-command-surface.md:262` and the OpenCode refusal in `UtilitiesStatusLineTargetCatalog.cs:68` also omit `commandcode`.

## SKIPPED STEPS / UNVERIFIED CLAIMS

No logs were supplied, and this review was read-only: builds, tests, and live ModApi compatibility were not verified. CodeGraph and documentation MCP tools were unavailable; the documentation-index fallback was used.

## CHECKED

- **holds** — Default selection includes four targets: `UtilitiesStatusLineTargetCatalog.cs:21-26`.
- **holds** — CommandCode stages outside its auto-load directory: `StatusLineTargetRoots.cs:84,120`.
- **holds** — Artifact and receipt map to `commandcode`: `UtilitiesStatusLineProductArtifactSource.cs:67`; `StatusLineReceiptStore.cs:242`.
- **holds** — Status, doctor and remove iterate the target catalog: `UtilitiesStatusLineStatusCommand.cs:44`; `UtilitiesStatusLineDoctorCommand.cs:58`; `UtilitiesStatusLineRemoveCommand.cs:59`.
- **holds** — No cost segment is rendered: `statusbar.ts:82-103`.
- **holds** — Missing capabilities trigger a clear: `statusbar.ts:197-199`.
- **holds** — Invalid turn numbers do not replace the previous turn: `statusbar.ts:261-262`.
- **BROKEN** — Missing usage remains distinguishable from zero: `statusbar.ts:151-160`.
- **BROKEN** — Host failures cannot escape or leave a stale bar: `statusbar.ts:212,247-252`.
- **BROKEN** — User-controlled identity text is safe for the terminal: `statusbar.ts:84-86`.
- **BROKEN** — Manual activation preserves existing files and works on a fresh mods directory: `UtilitiesStatusLineActivationGuidance.cs:62`.
- **BROKEN** — Regression assertions prove the final turn and hook-failure clear: `UtilitiesStatusLineArtifactTests.cs:739,772`.
- **BROKEN** — All published target lists agree: `UtilitiesStatusLineSettings.cs:11`; `docs/cli-command-surface.md:262`.
