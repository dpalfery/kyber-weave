import { useState, useMemo } from 'react'
import { useQuery } from '@tanstack/react-query'
import { cn, fmtRunTimestamp, shortRunId, usd } from '../lib/utils.js'
import { Card } from '../components/ui/card.js'
import { Skeleton } from '../components/ui/skeleton.js'
import {
  fetchHarness,
  fetchRuns,
  fetchFindings,
  type FindingsPage,
  type KyberHarnessSummary,
  type KyberRunSummary,
  type ScorecardData,
} from '../lib/kyberApi.js'
import {
  HierarchyBreadcrumb,
  Scorecard,
  FindingList,
  ContextPressureStrip,
  BaselineSelect,
} from '../components/analysis/index.js'

export interface HarnessDetailProps {
  harnessId: string
  initialHarness?: KyberHarnessSummary
  initialRuns?: KyberRunSummary[]
  initialFindings?: FindingsPage
  onSelectAll?: () => void
  onSelectRun?: (runId: string) => void
  onSelectFinding?: (findingId: string) => void
  onSelectTurn?: (turnIndex: number, executionId?: string, runId?: string) => void
}

export function HarnessDetail({
  harnessId,
  initialHarness,
  initialRuns,
  initialFindings,
  onSelectAll,
  onSelectRun,
  onSelectFinding,
  onSelectTurn,
}: HarnessDetailProps) {
  const [baseline, setBaseline] = useState('none')

  // Query harness rollup
  const {
    data: harnessData,
    isLoading: loadingHarness,
    isError: harnessError,
  } = useQuery({
    queryKey: ['kyber-harness', harnessId],
    queryFn: () => fetchHarness(harnessId),
    initialData: initialHarness,
  })

  // Query recent runs for this harness
  const { data: runsData, isLoading: loadingRuns } = useQuery({
    queryKey: ['kyber-runs', harnessId],
    queryFn: () => fetchRuns(harnessId),
    initialData: initialRuns,
  })

  // Query findings scoped to this harness
  const { data: findingsData, isLoading: loadingFindings } = useQuery({
    queryKey: ['kyber-findings', harnessId],
    queryFn: () => fetchFindings({ harness: harnessId }),
    initialData: initialFindings,
  })

  const harness = harnessData ?? initialHarness
  const runs = runsData ?? []
  // Server-side harness filter (issue #191): the envelope carries the
  // harness's whole set, not a post-fetch slice.
  const findings = findingsData?.findings ?? []

  // A missing rollup is not the same as missing telemetry, and conflating the two
  // is the failure ADR 0011 forbids: the six dimensions would read "telemetry
  // missing" for telemetry that was collected and simply never aggregated. The
  // `harness_rollup` table is a cache over sessions, runs and executions, so an
  // absent row means the build stage has not run — say that instead.
  const rollupMissing = harness === undefined && !loadingHarness
  const unbuiltReason =
    'Harness rollup not built: recorded runs exist but have not been aggregated. ' +
    'Run `kyberdash kyber build` to rebuild the derived tables.'

  const lookedUp = harness?.lookedUpWindowSessions ?? 0

  // Construct honest 6-dimension scorecard for this harness (no composite score per D3!)
  const scorecardData: ScorecardData = useMemo(() => {
    const hasPressure = typeof harness?.contextPressureMedian === 'number'
    const pressureTag = harness?.measurability?.context_pressure_median
    const pressureBasis =
      pressureTag === 'derived' ? 'Derived across runs' : pressureTag === 'measured' ? 'Measured across runs' : 'Across runs'
    const hasCache = typeof harness?.cacheHitRate === 'number'
    const hasYield = typeof harness?.toolYield === 'number'
    const hasDelegation = typeof harness?.delegationOverhead === 'number'

    return {
      dimensions: {
        contextHygiene: {
          key: 'contextHygiene',
          name: 'Context Hygiene',
          value: hasPressure ? harness!.contextPressureMedian : null,
          formatted: hasPressure ? `${Math.round(harness!.contextPressureMedian! * 100)}%` : undefined,
          status: hasPressure ? 'measured' : 'not_measurable',
          reason: hasPressure
            ? pressureBasis
            : rollupMissing
              ? unbuiltReason
              : 'Telemetry missing: context pressure unrecorded on this harness',
          measurementClass: 'deterministic',
        },
        cacheEfficiency: {
          key: 'cacheEfficiency',
          name: 'Cache Efficiency',
          value: hasCache ? harness!.cacheHitRate : null,
          formatted: hasCache ? `${Math.round(harness!.cacheHitRate! * 100)}%` : undefined,
          status: hasCache ? 'measured' : 'not_measurable',
          reason: hasCache
            ? 'Measured prompt cache read ratio'
            : rollupMissing
              ? unbuiltReason
              : 'Telemetry missing: harness does not export cache read/creation counters',
          measurementClass: hasCache ? 'inferred' : 'coverage-gap',
        },
        toolYield: {
          key: 'toolYield',
          name: 'Tool Yield',
          value: hasYield ? harness!.toolYield : null,
          formatted: hasYield ? `${harness!.toolYield!.toFixed(1)}x` : undefined,
          status: hasYield ? 'measured' : 'not_measurable',
          reason: hasYield
            ? 'Active calls per resident schema token'
            : rollupMissing
              ? unbuiltReason
              : 'Telemetry missing: tool call definitions or invocations absent',
        },
        skillUtilisation: {
          key: 'skillUtilisation',
          name: 'Skill Utilisation',
          status: 'not_measurable',
          reason: rollupMissing ? unbuiltReason : 'Skill activation is not observed on this harness',
          measurementClass: 'coverage-gap',
        },
        delegationOverhead: {
          key: 'delegationOverhead',
          name: 'Delegation Overhead',
          value: hasDelegation ? harness!.delegationOverhead : null,
          formatted: hasDelegation ? `${Math.round(harness!.delegationOverhead! * 100)}%` : undefined,
          status: hasDelegation ? 'measured' : 'not_measurable',
          reason: hasDelegation
            ? 'Observed delegation handoff ratio'
            : rollupMissing
              ? unbuiltReason
              : 'Single-agent executions or uninstrumented subagent tree',
        },
        continuity: {
          key: 'continuity',
          name: 'Continuity',
          status: 'not_measurable',
          reason: rollupMissing ? unbuiltReason : 'User corrections and turn recovery unrecorded',
          measurementClass: 'coverage-gap',
        },
      },
      secondaryCost: {
        costUsd: harness?.costUsd ?? null,
        basis: 'harness_rollup',
        // A priced zero is derived, not missing (review follow-up: Copilot C7).
        status: harness?.costUsd != null ? 'derived' : 'not_measurable',
      },
    }
  }, [harness, rollupMissing, unbuiltReason])

  const payloadCounts =
    harness?.payload !== null && typeof harness?.payload === 'object'
      ? (harness.payload as { sessionCount?: unknown; runCount?: unknown })
      : undefined
  const payloadSessionCount =
    typeof payloadCounts?.sessionCount === 'number' ? payloadCounts.sessionCount : undefined
  const payloadRunCount = typeof payloadCounts?.runCount === 'number' ? payloadCounts.runCount : undefined
  // Live list and served rollup must agree on the label. Prefer the live run
  // list and the served session count (routes overlay live table counts) so
  // the header cannot read 67 while the matrix reads 66.
  const sessionCount = harness?.sessionCount ?? payloadSessionCount ?? '—'
  const runCount = harness?.runCount ?? payloadRunCount ?? runs.length

  const coveragePct =
    typeof harness?.fieldCoverage === 'number'
      ? `${Math.round(harness.fieldCoverage * 100)}%`
      : '—'

  return (
    <div className="flex flex-col gap-4" data-testid="page-harness">
      {/* Top Header & Spine Navigation */}
      <div className="flex flex-wrap items-center justify-between gap-3">
        <HierarchyBreadcrumb
          harness={harnessId}
          onSelectAll={onSelectAll}
        />
        <BaselineSelect value={baseline} onChange={setBaseline} />
      </div>

      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <div>
          <div className="flex items-center gap-2">
            <h2 className="font-display text-2xl font-bold tracking-tight text-foreground capitalize">
              {harness?.name || harnessId}
            </h2>
            <span className="rounded bg-interactive-secondary px-2 py-0.5 font-mono text-xs text-primary">
              Level 2: Harness
            </span>
          </div>
          <p className="text-xs text-muted-foreground mt-0.5">
            Aggregated rollup metrics, 6-dimension diagnostic posture, and recent runs for{' '}
            <span className="font-mono text-foreground">{harnessId}</span>.
          </p>
        </div>

        <div className="flex items-center gap-3 text-xs">
          <div className="rounded border border-border/70 bg-card px-3 py-1.5 text-right">
            <div className="text-[10px] uppercase tracking-wider text-tertiary-foreground">
              Field Coverage
            </div>
            <div className="font-mono font-semibold text-foreground">{coveragePct}</div>
          </div>
          <div className="rounded border border-border/70 bg-card px-3 py-1.5 text-right">
            <div className="text-[10px] uppercase tracking-wider text-tertiary-foreground">
              Sessions
            </div>
            <div className="font-mono font-semibold text-foreground" data-testid="harness-session-count">
              {sessionCount}
            </div>
          </div>
          <div className="rounded border border-border/70 bg-card px-3 py-1.5 text-right">
            <div className="text-[10px] uppercase tracking-wider text-tertiary-foreground">
              Recorded Runs
            </div>
            <div className="font-mono font-semibold text-foreground" data-testid="harness-run-count">
              {runCount}
            </div>
          </div>
        </div>
      </div>

      {/* Findings first on the harness spine (B1). Keep fetchFindings({ harness }). */}
      {loadingFindings ? (
        <Skeleton className="h-44 w-full" />
      ) : (
        <FindingList
          findings={findings}
          title={`${harness?.name || harnessId} Diagnostic Findings`}
          description="Deterministic waste outranks inferred claims."
          onSelectFinding={onSelectFinding}
          onSelectTurn={(turnIdx, execId) => onSelectTurn?.(turnIdx, execId)}
        />
      )}

      {rollupMissing && (
        <div
          data-testid="harness-rollup-missing"
          className="rounded border border-amber-500/40 bg-amber-500/10 px-3 py-2 text-xs text-amber-700 dark:text-amber-300"
        >
          <span className="font-semibold">Scorecard unavailable: harness rollup not built.</span>{' '}
          {runs.length > 0
            ? `${runs.length} run${runs.length === 1 ? '' : 's'} are recorded for this harness, but the aggregate row is missing`
            : 'No aggregate row exists for this harness'}
          {harnessError ? ' (the harness endpoint returned no rollup)' : ''}. The six dimensions
          below are blank because nothing has been aggregated — not because the harness withheld
          telemetry. Rebuild the derived tables with{' '}
          <code className="font-mono">kyberdash kyber build</code>.
        </div>
      )}

      {/* Scorecard for this harness (NO composite score per D3, secondary cost per D9) */}
      <Scorecard
        data={scorecardData}
        title={`${harness?.name || harnessId} Diagnostic Scorecard`}
      />

      {/* Context Pressure Strip */}
      <ContextPressureStrip
        label={
          lookedUp > 0
            ? `Context Pressure (context size looked up, not reported, for ${lookedUp} session${lookedUp === 1 ? '' : 's'})`
            : undefined
        }
        pressureMedian={harness?.contextPressureMedian}
        pressureP95={harness?.contextPressureP95}
        isUnmeasurable={typeof harness?.contextPressureMedian !== 'number'}
        unmeasuredReason={
          rollupMissing ? unbuiltReason : 'Telemetry missing: context pressure unrecorded on this harness'
        }
      />

      {/* Recent Runs Table (Level 3 Drill-Down) */}
      <Card className="p-4" data-testid="harness-runs-table">
        <div className="flex items-center justify-between border-b border-border/60 pb-3 mb-3">
          <div>
            <h3 className="text-xs font-semibold uppercase tracking-wider text-heading">
              Recent Runs ({runs.length})
            </h3>
            <p className="text-[11px] text-muted-foreground mt-0.5">
              Select any row to drill down into Level 3 (Run Detail), execution trees, and turn inspections.
            </p>
          </div>
        </div>

        {loadingRuns ? (
          <div className="flex flex-col gap-2">
            {Array.from({ length: 3 }).map((_, i) => (
              <Skeleton key={i} className="h-12 w-full" />
            ))}
          </div>
        ) : runs.length === 0 ? (
          <div className="my-6 rounded border border-dashed border-border p-6 text-center text-xs text-muted-foreground">
            No runs recorded yet for harness <span className="font-mono">{harnessId}</span>.
          </div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-left text-xs">
              <thead>
                <tr className="border-b border-border text-[11px] font-semibold text-tertiary-foreground uppercase tracking-wider">
                  <th className="py-2.5 px-3">Run ID</th>
                  <th className="py-2.5 px-3">Started</th>
                  <th className="py-2.5 px-3">Label / Task</th>
                  <th className="py-2.5 px-3">Grouping Basis</th>
                  <th className="py-2.5 px-3 text-right">Executions</th>
                  <th className="py-2.5 px-3 text-right">Turns</th>
                  <th className="py-2.5 px-3">Outcome</th>
                  <th className="py-2.5 px-3 text-right">Findings</th>
                  {/* Decision D9: Secondary derived cost */}
                  <th className="py-2.5 px-3 text-right text-tertiary-foreground font-normal italic">
                    Cost (derived)
                  </th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border/40">
                {runs.map((r) => {
                  const isDerived = r.groupingBasis === 'derived'
                  const outcomeStatus = r.outcome?.status || 'unobserved'
                  const started = fmtRunTimestamp(r.started)

                  return (
                    <tr
                      key={r.runId}
                      data-testid={`drill-run-${r.runId}`}
                      role="button"
                      tabIndex={0}
                      aria-label={`Inspect run ${r.runId}`}
                      onClick={() => onSelectRun?.(r.runId)}
                      onKeyDown={(e) => {
                        if (e.key === 'Enter' || e.key === ' ') {
                          e.preventDefault()
                          onSelectRun?.(r.runId)
                        }
                      }}
                      className="cursor-pointer transition-colors hover:bg-interactive-secondary/30 focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-inset focus-visible:ring-primary"
                    >
                      <td
                        className="py-2.5 px-3 font-mono text-xs text-primary font-medium whitespace-nowrap"
                        title={r.runId}
                      >
                        {shortRunId(r.runId, r.harness)}
                      </td>
                      <td className="py-2.5 px-3 whitespace-nowrap" title={started.full}>
                        <div className="text-foreground">{started.date}</div>
                        {started.time && (
                          <div className="text-[10px] font-mono tabular-nums text-tertiary-foreground">
                            {started.time}
                          </div>
                        )}
                      </td>
                      <td className="py-2.5 px-3">
                        <div className="font-medium text-foreground truncate max-w-[200px]">
                          {r.label || 'untitled run'}
                        </div>
                        {r.workingDirectory && (
                          <div className="text-[10px] font-mono text-tertiary-foreground truncate max-w-[200px]">
                            {r.workingDirectory}
                          </div>
                        )}
                      </td>
                      {/* Decision D13: Explicit vs Derived grouping basis */}
                      <td className="py-2.5 px-3">
                        <span
                          data-testid="run-grouping-basis"
                          className={cn(
                            'rounded px-1.5 py-0.5 text-[10px] font-mono',
                            isDerived
                              ? 'bg-amber-500/10 text-amber-600 dark:text-amber-400'
                              : 'bg-interactive-secondary text-foreground',
                          )}
                          title={
                            isDerived
                              ? `Derived grouping rule: ${r.groupingRule || 'working-directory + bounded time-gap'}`
                              : 'Explicit run boundary emitted by harness'
                          }
                        >
                          {r.groupingBasis}
                        </span>
                      </td>
                      <td className="py-2.5 px-3 text-right font-mono tabular-nums text-foreground">
                        {r.executionCount ?? 1}
                      </td>
                      {/* Re-review #2 (Kilo 4): the subtotal marker sits on
                          the cell whose figure is partial — never blanket on
                          cost when the gap is turns. */}
                      <td
                        className="py-2.5 px-3 text-right font-mono tabular-nums text-foreground"
                        title={r.partialFields?.includes('turnCount') ? 'Partial total: some sessions in this run lack measured figures' : undefined}
                      >
                        {r.turnCount ?? '—'}
                        {r.turnCount != null && r.partialFields?.includes('turnCount') && (
                          <span className="ml-1 italic text-muted-foreground/80">(partial)</span>
                        )}
                      </td>
                      <td className="py-2.5 px-3">
                        <span
                          className={cn(
                            'rounded px-1.5 py-0.5 text-[10px] font-medium uppercase',
                            outcomeStatus === 'success'
                              ? 'bg-emerald-500/10 text-emerald-600 dark:text-emerald-400'
                              : outcomeStatus === 'failure'
                                ? 'bg-red-500/10 text-red-600 dark:text-red-400'
                                : 'bg-interactive-secondary text-tertiary-foreground',
                          )}
                        >
                          {outcomeStatus}
                        </span>
                      </td>
                      <td className="py-2.5 px-3 text-right font-mono tabular-nums text-amber-500 dark:text-amber-400">
                        {r.findingCount ?? 0}
                      </td>
                      {/* Decision D9: Secondary derived cost. A priced zero is a
                          measurement (cost.ts renders a genuine $0.00), and a
                          partial sum is marked — neither renders as missing
                          (review follow-up: Copilot C7, Kilo K3). */}
                      <td
                        className="py-2.5 px-3 text-right font-mono tabular-nums text-muted-foreground/80"
                        title={r.costStatus === 'partial' || r.partialFields?.includes('costUsd') ? 'Partial total: some sessions in this run lack measured figures' : undefined}
                      >
                        {r.costUsd != null ? (
                          <>
                            {usd(r.costUsd)}
                            {(r.costStatus === 'partial' || r.partialFields?.includes('costUsd')) && (
                              <span className="ml-1 italic">(partial)</span>
                            )}
                          </>
                        ) : (
                          '—'
                        )}
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
        )}
      </Card>
    </div>
  )
}
