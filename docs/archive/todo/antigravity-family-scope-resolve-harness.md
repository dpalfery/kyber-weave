---
id: archive/todo/antigravity-family-scope-resolve-harness
title: Antigravity family scope is shadowed by the descriptor id
doc-type: todo
component: KyberDash
status: superseded
owner: dpalfery
last-reviewed: 2026-12-31
documentation-impact: extends-component
impact-components: [KyberDash]
---

# Antigravity family scope is shadowed by the descriptor id

> [!NOTE]
> **Delivered 2026-12-31.** `TranscriptIngestionService.ResolveLocalHarnesses` expands a family name that has no local
> files of its own to its members, and keeps an id with local files resolving to itself. A test pins both cases.

This was written about the TypeScript engine, which is gone. `resolveHarnessScope` (`dash/src/refresh/registry.ts`)
checked `descriptorFor(id)` before it expanded a family. So `--harness antigravity` selected only the
`~/.gemini/antigravity` descriptor, and never `antigravity-cli` or `antigravity-ide`, and a single family import missed
the CLI conversations.

The C# engine first shipped with no scope at all: an import ignored the harnesses it was given and read every one.

## Decisions

| ID | Question | Answer / decision | Where it is recorded |
|---|---|---|---|
| AF1 | What does a name with local files of its own select? | Only itself. `antigravity` does not include `antigravity-cli`; name each one. | [Import folder history](../../dash/runbook.md#2c-import-folder-history-kyber-import-history) |
| AF2 | What does a family name with no local files of its own select? | Every member that has them. `copilot` selects `copilot-cli` and `copilot-vscode`. | [Import folder history](../../dash/runbook.md#2c-import-folder-history-kyber-import-history) |

## Design harvest

| ID | Target component | Target doc type | Target doc | Durable item |
|---|---|---|---|---|
| AFH1 | KyberDash | runbook | [Import folder history](../../dash/runbook.md#2c-import-folder-history-kyber-import-history) | A harness with no local history is refused, not skipped. |

## Closeout mapping

| ID | Destination | Impact component | Last-reviewed | Status |
|---|---|---|---|---|
| AF1, AF2, AFH1 | [Import folder history](../../dash/runbook.md#2c-import-folder-history-kyber-import-history) | KyberDash | 2026-12-31 | archived |
