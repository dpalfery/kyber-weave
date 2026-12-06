import { cn } from '../lib/utils.js'
import type { KyberTurnSkillsEntry } from '../lib/kyberApi.js'

/** True when a served value is a not-measurable verdict rather than a measured value. */
function unmeasured(value: unknown): value is { availability: 'not_measurable'; reason: string } {
  return (
    typeof value === 'object' &&
    value !== null &&
    !Array.isArray(value) &&
    (value as { availability?: unknown }).availability === 'not_measurable'
  )
}

/** The served reason, shown verbatim; a fixed fallback only when the engine omitted it. */
function reasonOf(value: { reason: string }): string {
  return typeof value.reason === 'string' && value.reason.length > 0 ? value.reason : 'not measurable'
}

export interface TurnSkillsPanelProps {
  /** The turn content route's `skills` entry; absent when the route served none. */
  skills?: KyberTurnSkillsEntry
  className?: string
}

/**
 * The turn page's skills panel: the skills this one turn listed and invoked, as
 * the content route served them. The browser never counts, sorts or infers a
 * skill here — an empty side reads "none on this turn", and a not-measurable
 * side reads the served reason. This panel never says "skills available": a
 * listing belongs to the turn it arrived on, not to later turns (D2).
 */
export function TurnSkillsPanel({ skills, className }: TurnSkillsPanelProps) {
  if (skills === undefined || skills === null) return null

  const rootClass = cn('rounded-lg border border-border bg-card p-4 text-card-foreground shadow-xs', className)

  if (unmeasured(skills)) {
    return (
      <div data-testid="turn-skills-panel" className={rootClass}>
        <div className="flex items-center gap-2">
          <span className="rounded-sm bg-amber-500/10 px-2 py-0.5 text-xs font-semibold text-amber-600 dark:text-amber-400">
            Not Measurable
          </span>
          <h3 className="text-sm font-semibold text-foreground">Skills on this turn</h3>
        </div>
        <p className="mt-2 text-xs text-muted-foreground">{reasonOf(skills)}</p>
      </div>
    )
  }

  return (
    <div data-testid="turn-skills-panel" className={cn(rootClass, 'space-y-3')}>
      <h3 className="text-sm font-semibold text-foreground">Skills on this turn</h3>

      <SkillSide
        label="Listed"
        sideTestId="turn-skills-listed"
        noneTestId="turn-skills-listed-none"
        values={skills.listed}
        renderMeasured={(names) =>
          names.map((skill) => (
            <span
              key={skill.name}
              data-testid={`turn-skill-listed-${skill.name}`}
              className="rounded border border-border px-1.5 py-0.5 text-[11px] font-medium text-foreground"
            >
              {skill.name}
            </span>
          ))
        }
      />

      <SkillSide
        label="Invoked"
        sideTestId="turn-skills-invoked"
        noneTestId="turn-skills-invoked-none"
        values={skills.invoked}
        notMeasurableNote="Which skills this turn invoked is not measurable."
        renderMeasured={(names) =>
          names.map((name) => (
            <span
              key={name}
              data-testid={`turn-skill-invoked-${name}`}
              className="rounded border border-emerald-500/30 bg-emerald-500/15 px-1.5 py-0.5 text-[11px] font-medium text-emerald-700 dark:text-emerald-300"
            >
              {name}
            </span>
          ))
        }
      />
    </div>
  )
}

interface SkillSideProps<T> {
  label: string
  sideTestId: string
  noneTestId: string
  values: T[] | { availability: 'not_measurable'; reason: string }
  notMeasurableNote?: string
  renderMeasured: (names: T[]) => React.ReactNode
}

/** One side of the entry: its names, a plain "none on this turn", or the served reason. */
function SkillSide<T>({ label, sideTestId, noneTestId, values, notMeasurableNote, renderMeasured }: SkillSideProps<T>) {
  return (
    <div data-testid={sideTestId}>
      <div className="mb-1 text-[11px] uppercase tracking-wider text-tertiary-foreground">{label}</div>
      {unmeasured(values) ? (
        <p className="text-[11px] text-amber-700 dark:text-amber-300">
          {notMeasurableNote ? `${notMeasurableNote} ` : ''}
          {reasonOf(values)}
        </p>
      ) : values.length === 0 ? (
        <p data-testid={noneTestId} className="text-[11px] text-muted-foreground">
          none on this turn
        </p>
      ) : (
        <div className="flex flex-wrap gap-1.5">{renderMeasured(values)}</div>
      )}
    </div>
  )
}
