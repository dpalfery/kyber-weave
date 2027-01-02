---
id: archive/todo/otel-nested-attribute-values-not-identity-stripped
title: A nested attribute value is not identity-stripped
doc-type: todo
component: KyberDash
status: archived
owner: dpalfery
last-reviewed: 2027-01-02
documentation-impact: extends-component
impact-components: [KyberDash]
---

# A nested attribute value is not identity-stripped

Delivered on 2027-01-02 (issue [#934](https://github.com/dpalfery/kyber-weave/issues/934)):
`OtlpCollector.StripIdentityAttributes` now removes account-identity keys from nested map and
array attribute values at the OTLP decode seam, at every depth the decoders accept.
See the ingest-layer `OtlpCollector` row and native metrics section in
[dash/architecture.md](../../dash/architecture.md). The sections up to Decisions describe the code
before that change.

The OTLP receiver strips account identity at the decode seam, before anything is stored. It does
so for a span's attributes, a span's resource attributes, a log's attributes, a log's resource
attributes, a metric's resource attributes and a metric point's own attributes.

The stripping works on the **keys** of an attribute map. An attribute whose value is a nested
key-value list was decoded into a nested map, and the nested map's own keys were never examined:
the outer map was filtered by key, and the nested map was a value that was kept whole. An exporter
that put `user.email` or `organization.id` inside a key-value-list attribute therefore kept that
identity in the stored row, where the same key at the top level would have been stripped.

This was pre-existing and applied to every signal the receiver decodes. It became visible because
a metric point's own attributes were found to be reaching the store unstripped at the top level
(which was fixed earlier), which left the nested shape as the remaining case.

**Decision (D1, plan 2027-01-02):** recurse through nested maps and arrays at every depth,
implemented inside `StripIdentityAttributes` so JSON and protobuf decode paths share one contract.

## Decisions

| ID | Question | Answer / decision | Where it is recorded |
|---|---|---|---|
| NES1 | Should nested OTLP attribute values be identity-stripped? | Yes: recurse through nested maps and arrays at decode, at every depth the decoders accept, via `StripIdentityAttributes`. | [Ingest layer](../../dash/architecture.md#ingest-layer) (`OtlpCollector` row) and [native metrics](../../dash/architecture.md#factorys-native-opentelemetry-path-authorized-complementary) |

## Design harvest

| ID | Target component | Target doc type | Target doc | Durable item |
|---|---|---|---|---|
| NESH1 | KyberDash | architecture | [Ingest layer](../../dash/architecture.md#ingest-layer) | Nested attribute maps and arrays lose account-identity keys at the OTLP decode seam before persistence. |

## Closeout mapping

| ID | Destination | Impact component | Last-reviewed | Status |
|---|---|---|---|---|
| NES1, NESH1 | [Ingest layer](../../dash/architecture.md#ingest-layer) and native metrics identity paragraphs | KyberDash | 2027-01-02 | archived |