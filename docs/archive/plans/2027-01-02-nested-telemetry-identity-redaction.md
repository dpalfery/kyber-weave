---
id: plans/2027-01-02-nested-telemetry-identity-redaction
title: Nested OTLP attribute values lose account identity at decode
doc-type: plan
status: archived
component: KyberDash
owner: dpalfery
last-reviewed: 2027-01-02
task-file: none
documentation-impact: extends-component
impact-components:
  - KyberDash
---

# Nested OTLP attribute values lose account identity at decode

Status: Completed
Date: 2027-01-02
Goal: Apply the OTLP receiver's account-identity stripping uniformly inside nested attribute containers before persistence.

## Request

Issue [#934](https://github.com/dpalfery/kyber-weave/issues/934) closes the todo
[otel-nested-attribute-values-not-identity-stripped](../todo/otel-nested-attribute-values-not-identity-stripped.md).

- R1: After decode, identity keys (`user.email`, `organization.id`, …) are removed from every nested map the OTLP AnyValue shapes allow (key-value lists and maps reached through arrays), not only from the top-level attribute map.
- R2: Non-identity keys and scalar values inside those containers are preserved verbatim.
- R3: Redaction reaches every depth the decoders accept. The protobuf and JSON decoders refuse input nested deeper, which bounds the work.
- R4: Synthetic in-memory fixtures only; no counter-handling changes (#686 is separate).

## Decisions

| ID | Decision | Options considered | Why |
|---|---|---|---|
| D1 | Recurse through nested maps and arrays at every depth | One-level kvlist only; stop at `MaxProtobufDepth`; document top-level-only stripping | Defensive privacy: exporters can place identity inside kvlist attributes, and a depth cap would store what lies below it |
| D2 | Implement redaction inside `StripIdentityAttributes` on decoded `JsonElement` trees | Strip during `AttributesFromJson` / `PbKeyValues` only | One seam already called on every signal; JSON and protobuf paths both benefit |
| D3 | No ADR | New ADR for privacy seam | Refines existing decode contract documented in architecture; ADR waiver below |

## Design harvest

| ID | Fact | Target component | Target doc type |
|---|---|---|---|
| H1 | `OtlpCollector.StripIdentityAttributes` removes account-identity keys from nested map/array attribute values at every depth the decoders accept | KyberDash | architecture |
| H2 | The guarantee applies at the decode seam for spans, logs, and metric points (JSON and protobuf) before any store write | KyberDash | architecture |
| H3 | Todo `otel-nested-attribute-values-not-identity-stripped` is archived as delivered by this change | KyberDash | todo index |

## Tasks

- [x] T1: Plan and index row.
- [x] T2: Failing tests in `dash/server.tests/KyberDash.Domain.Tests/OtlpCollectorIdentityTests.cs` (nested kvlist, array-wrapped kvlist, preserved non-identity fields, every depth, protobuf).
- [x] T3: `OtlpCollector.StripIdentityAttributes` recursive redaction in `dash/server/KyberDash.Domain/OtlpCollector.cs`.
- [x] T4: Harvest into architecture and todo archive; draft PR.

## Test plan

- `dotnet test dash/server.tests/KyberDash.Domain.Tests/KyberDash.Domain.Tests.csproj --filter FullyQualifiedName~OtlpCollectorIdentity`
- Extend `CanonIngestTests.OtlpCollectorDecodesTracesLogsStripsIdentityAndDerivesDeterministicLogId` only if needed (prefer dedicated class).
- `kyber-weave review gates . --agent dev-medium --task nested-telemetry-identity-redaction --paths <each touched file>`

## Documentation to update

- `docs/dash/architecture.md` (OTLP identity stripping at decode; nested containers)
- `docs/archive/todo/otel-nested-attribute-values-not-identity-stripped.md` and `docs/todo/README.md` (archive row)
- Retire issue #934 linkage in completion summary

## Risks

Deeply nested payloads add CPU on the decode hot path; the decoders' nesting and size limits contain the worst case, and a value without an identity key is not rebuilt.

## Completion summary

Nested account-identity keys are stripped inside OTLP attribute maps and nested map/array values at
decode via `RedactIdentityInNestedValue`, at every depth the decoders accept. Tests:
`OtlpCollectorIdentityTests` and existing `CanonIngestTests` OTLP decode test still pass.
Gates: `review gates --agent dev-medium --task nested-telemetry-identity-redaction` on touched C#
files — dash-format-*, dash-build, dash-unit-domain (162), dash-unit-application (840), all green.

Closes [#934](https://github.com/dpalfery/kyber-weave/issues/934).

## Closeout mapping

| ID | Destination | Documentation impact | Impact components | Last reviewed | Status | ADR disposition |
|---|---|---|---|---|---|---|
| D1 | [dash/architecture.md](../../dash/architecture.md) ingest-layer `OtlpCollector` row and native metrics identity paragraph | extends-component | KyberDash | 2027-01-02 | harvested | no ADR — ADR waiver: refines existing decode privacy seam |
| D2 | [dash/architecture.md](../../dash/architecture.md) ingest-layer `OtlpCollector` row | extends-component | KyberDash | 2027-01-02 | harvested | no ADR — ADR waiver: single-method implementation detail |
| D3 | Documentation waiver — no ADR; decision recorded only in this plan's Decisions table | no-design-change | — | 2027-01-02 | waived | no ADR — ADR waiver: stated in Decisions |
| H1 | [dash/architecture.md](../../dash/architecture.md) ingest-layer `OtlpCollector` row | extends-component | KyberDash | 2027-01-02 | harvested | no ADR — ADR waiver: documents behaviour |
| H2 | [dash/architecture.md](../../dash/architecture.md) native metrics section | extends-component | KyberDash | 2027-01-02 | harvested | no ADR — ADR waiver: documents behaviour |
| H3 | Documentation waiver — source todo archived under `docs/archive/todo/` with inventory row in [todo/README.md](../../todo/README.md); behavioural contract lives in architecture | extends-component | KyberDash | 2027-01-02 | archived | no ADR — ADR waiver: todo retirement |