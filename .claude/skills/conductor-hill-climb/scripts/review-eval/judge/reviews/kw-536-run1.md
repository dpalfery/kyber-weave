# Metrics protobuf review

**Four defects and one documentation error found.** The decoder can silently corrupt or lose metric values; the new tests miss some of those cases.

## FAILURES

- **Critical — `dash/src/otel/receiver.ts:1336`:** A protobuf gauge whose `as_double` field uses the wrong wire type can be accepted as a tiny floating-point value. `pbBigInt` does not distinguish a varint from fixed64, so the receiver stores corrupted data instead of rejecting the batch.
- **Critical — `dash/src/otel/receiver.ts:1357`:** Protobuf normally omits a scalar count of zero. An empty histogram therefore decodes with `count: null`, and the store persists absence instead of the measured zero. A summary’s non-optional zero sum is similarly lost at line 1359.
- **Minor — `dash/src/otel/receiver.ts:1406`:** A standard protobuf encoder omits `is_monotonic: false`; the decoder consequently omits `isMonotonic` instead of returning `false`.
- **Minor — `dash/src/otel/receiver.test.ts:1127`:** The exponential-histogram fixture takes the number-point branch, so it never writes the supplied count or sum. The test at line 1627 checks only names and kinds; it cannot detect broken exponential-histogram value decoding.

## VIOLATIONS

- **Minor — `docs/archive/plans/2026-11-07-otlp-metrics-protobuf.md:153`:** The closeout claims the telemetry inventory documents all five metric shapes and both protobuf media types. The cited inventory describes neither list, so the claimed documentation harvest is incomplete.

## CHECKED

- **holds** — Both protobuf media types reach the metrics decoder: `receiver.ts:1835`, `receiver.ts:1853`, `receiver.ts:2137`.
- **holds** — Resource and point identity attributes are stripped: `receiver.ts:1305`, `receiver.ts:1347`, `receiver.ts:1367`.
- **holds** — Scope and metric names are decoded: `receiver.ts:1309`, `receiver.ts:1382`.
- **holds** — Gauge and sum values use their respective numeric fields: `receiver.ts:1333`.
- **BROKEN** — Wrong numeric wire types must be rejected: `receiver.ts:1336`.
- **BROKEN** — Zero histogram counts and summary sums must remain zero: `receiver.ts:1357`.
- **BROKEN** — An omitted protobuf boolean must decode as false: `receiver.ts:1406`.
- **holds** — Histogram, exponential-histogram and summary dispatch use their distinct attribute fields: `receiver.ts:1421`, `receiver.ts:1439`, `receiver.ts:1457`.
- **holds** — A metric without a recognized shape remains unknown with no points: `receiver.ts:1473`.
- **holds** — Decoded metrics reach the existing admission and sink path: `receiver.ts:1853`, `receiver.ts:1864`.
- **BROKEN** — The exponential-histogram test must exercise its count and sum: `receiver.test.ts:1127`, `receiver.test.ts:1648`.
- **BROKEN** — Closeout destinations must contain the claims attributed to them: `docs/archive/plans/2026-11-07-otlp-metrics-protobuf.md:153`, `docs/dash/telemetry-inventory.md:34`.
- **holds** — The plan inventory links to the archived plan: `docs/plans/README.md:42`.

Tests and build could not be run in this read-only review.
