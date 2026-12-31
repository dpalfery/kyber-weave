// Text deletion setting: a focused display-layer control over the shared
// `textDeletionEnabled` and `textRetentionDays` (`GET|PUT /api/kyber/settings`).
//
// Deletion is the operator's choice and is off until they turn it on. Turning on sends the
// switch and the number of days in one request, so the engine never deletes with a new
// switch and an old number of days. Every other change sends only what it changes, so a tab
// that was open for a while cannot turn deletion back on. The deleting itself, and the validation that counts, belong to
// the engine.

import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'

import { fetchKyberSettings, updateKyberSettings, type KyberSettingsUpdate } from '../../lib/kyberApi.js'

const DAYS_MIN = 1
const DAYS_MAX = 3650

/** Whether a value is a number of days the engine accepts. */
function isDays(value: unknown): value is number {
  return typeof value === 'number' && Number.isSafeInteger(value) && value >= DAYS_MIN && value <= DAYS_MAX
}

/** The days the field holds, or null when the text cannot be a number of days. */
function parseDays(raw: string): number | null {
  if (!/^\d+$/.test(raw.trim())) return null
  const days = Number(raw.trim())
  return isDays(days) ? days : null
}

function daysText(days: number): string {
  return days === 1 ? '1 day' : `${days} days`
}

const BUTTON =
  'rounded-md border border-border px-2.5 py-1 text-xs font-medium text-foreground hover:bg-interactive-secondary disabled:cursor-not-allowed disabled:opacity-60'

export function TextDeletionSetting() {
  const queryClient = useQueryClient()
  const settings = useQuery({
    queryKey: ['kyber-settings'],
    queryFn: fetchKyberSettings,
    retry: false,
    refetchOnWindowFocus: false,
  })
  const [draft, setDraft] = useState<string | null>(null)

  const save = useMutation({
    mutationFn: (change: KyberSettingsUpdate) => updateKyberSettings(change),
    onSuccess: (next) => {
      queryClient.setQueryData(['kyber-settings'], next)
      setDraft(null)
    },
    onSettled: () => {
      void queryClient.invalidateQueries({ queryKey: ['kyber-settings'] })
    },
  })

  if (settings.isPending) {
    return <p className="text-xs text-muted-foreground">Reading the text deletion setting…</p>
  }

  const enabled = settings.data?.textDeletionEnabled
  const current = settings.data?.textRetentionDays
  // An engine that predates this setting answers without the two values. "Off" would be a guess, and so
  // would a number of days the engine does not accept.
  if (settings.isError || typeof enabled !== 'boolean' || !isDays(current)) {
    return (
      <p role="alert" data-testid="text-deletion-unknown" className="text-xs text-foreground">
        The text deletion setting could not be read, so no control for it is shown.
      </p>
    )
  }

  const text = draft ?? String(current)
  const parsed = parseDays(text)
  const submit = (change: KyberSettingsUpdate) => {
    if (!save.isPending) save.mutate(change)
  }

  return (
    <section
      data-testid="text-deletion-setting"
      aria-label="Delete old text"
      className="rounded-md border border-border bg-card px-3 py-2.5"
    >
      <p className="text-sm font-medium text-foreground">Delete old text</p>
      <p data-testid="text-deletion-state" role="status" className="mt-0.5 text-xs text-foreground">
        {enabled ? `On. The text of sessions with no activity for ${daysText(current)} is deleted.` : 'Off. No text is deleted.'}
      </p>
      <p className="mt-0.5 text-xs text-muted-foreground">
        Removes the stored prompts, replies and tool text of sessions with no recent activity, at each data refresh.
        This cannot be undone. Sessions, titles, token counts, costs and findings stay.
      </p>
      <div className="mt-2 flex flex-wrap items-center gap-2">
        <label className="text-xs text-foreground" htmlFor="text-deletion-days">
          Days to keep text
        </label>
        <input
          id="text-deletion-days"
          // Digits only, checked by `parseDays`; see the dashboard port field for why not `type="number"`.
          type="text"
          inputMode="numeric"
          pattern="[0-9]*"
          data-testid="text-deletion-days"
          className="w-20 rounded-md border border-border bg-background px-2 py-1 text-xs text-foreground disabled:cursor-not-allowed disabled:opacity-60"
          value={text}
          disabled={save.isPending}
          aria-invalid={parsed === null}
          aria-describedby={parsed === null ? 'text-deletion-error' : save.isError ? 'text-deletion-save-error' : undefined}
          onChange={(event) => {
            setDraft(event.target.value)
          }}
        />
        {enabled ? (
          <>
            <button
              type="button"
              data-testid="text-deletion-save-days"
              className={BUTTON}
              disabled={save.isPending || parsed === null || parsed === current}
              onClick={() => {
                if (parsed !== null) submit({ textRetentionDays: parsed })
              }}
            >
              Save days
            </button>
            {/* Turning off never waits for a valid draft. */}
            <button
              type="button"
              data-testid="text-deletion-turn-off"
              className={BUTTON}
              disabled={save.isPending}
              onClick={() => submit({ textDeletionEnabled: false })}
            >
              Turn off
            </button>
          </>
        ) : (
          <button
            type="button"
            data-testid="text-deletion-turn-on"
            className={BUTTON}
            disabled={save.isPending || parsed === null}
            onClick={() => {
              if (parsed !== null) submit({ textDeletionEnabled: true, textRetentionDays: parsed })
            }}
          >
            {parsed === null ? 'Turn on' : `Turn on and delete text after ${daysText(parsed)} without activity`}
          </button>
        )}
      </div>
      {parsed === null && (
        <p id="text-deletion-error" role="alert" data-testid="text-deletion-error" className="mt-1 text-xs text-foreground">
          Enter a whole number of days from {DAYS_MIN} to {DAYS_MAX}. Nothing was saved.
        </p>
      )}
      {save.isError && (
        <p
          id="text-deletion-save-error"
          role="alert"
          data-testid="text-deletion-save-error"
          className="mt-1 text-xs text-foreground"
        >
          The text deletion setting could not be saved.
        </p>
      )}
    </section>
  )
}
