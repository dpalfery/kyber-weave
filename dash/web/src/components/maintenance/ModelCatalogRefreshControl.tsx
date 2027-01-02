// Public model list control (issue #189).
//
// Context sizes the tools do not report are looked up in this list, so
// refreshing it is a maintenance action. The lines below are built from counts,
// times, model names and fixed reason codes, never from a remote error text.

import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'

import {
  fetchModelWindowStatus,
  jobRefusalLine,
  KyberApiError,
  refreshModelWindows,
  type ModelCatalogRefreshResult,
  type ModelWindowStatus,
} from '../../lib/kyberApi.js'
import { ACTION_BUTTON, HELPER_TEXT } from './controls.js'

const STATUS_KEY = ['kyber-model-windows']

// A Map, because a reason such as "toString" would find an inherited member of an object.
const FAILURE_TEXT = new Map([
  ['unreachable', 'the list could not be reached'],
  ['timed_out', 'the download took too long'],
  ['too_large', 'the file is larger than allowed'],
  ['unusable', 'the file is not a usable model list'],
])

function plural(count: number, noun: string): string {
  return `${count} ${noun}${count === 1 ? '' : 's'}`
}

function refreshLine(result: ModelCatalogRefreshResult): string {
  const [failed] = result.vendorsFailed
  if (failed !== undefined) {
    const why = FAILURE_TEXT.get(failed.reason ?? '') ?? 'the download failed'
    return `Not refreshed: ${why}. The stored list was left as it was.`
  }
  const { derivedRebuildCount: done, notRebuiltCount: left } = result
  return [
    'List updated.',
    done === null ? 'The server did not say how many sessions were recalculated.' : `${plural(done, 'session')} recalculated.`,
    left === null && 'The server did not say how many could not be recalculated.',
    left !== null && left > 0 && `${plural(left, 'session')} could not be recalculated, and may show the old size.`,
  ]
    .filter(Boolean)
    .join(' ')
}

function refusalLine(error: unknown): string {
  if (error instanceof KyberApiError && error.status === 409) {
    return `${jobRefusalLine(error.refusal)} The stored list was left as it was.`
  }
  return error instanceof KyberApiError && error.status === 403
    ? 'KyberDash refused the refresh: it refuses a request that comes from another machine or has an Origin header, and a browser page always sends that header. The stored list was left as it was.'
    : 'The refresh failed. See the KyberDash log for the cause.'
}

function listLine(status: ModelWindowStatus): string {
  const origin = status.lastRefreshAt === null ? 'from the copy that came with KyberDash' : `downloaded ${status.lastRefreshAt}`
  const size = status.rowCount === null ? 'Unknown number of models' : plural(status.rowCount, 'model')
  return `${size} listed, ${origin}.`
}

export function ModelCatalogRefreshControl() {
  const queryClient = useQueryClient()
  const { data: status, isError } = useQuery({ queryKey: STATUS_KEY, queryFn: fetchModelWindowStatus })
  const [inFlight, setInFlight] = useState(false)
  const [outcome, setOutcome] = useState<string | null>(null)

  const refresh = async () => {
    setInFlight(true)
    try {
      const result = await refreshModelWindows()
      // A status read that started before the refresh would put the old list back on the page.
      await queryClient.cancelQueries({ queryKey: STATUS_KEY })
      queryClient.setQueryData<ModelWindowStatus>(STATUS_KEY, result)
      setOutcome(refreshLine(result))
    } catch (error) {
      setOutcome(refusalLine(error))
      // A refresh can break off after it has stored the new list.
      void queryClient.invalidateQueries({ queryKey: STATUS_KEY })
    } finally {
      setInFlight(false)
    }
  }

  return (
    <div className="mt-density-cluster">
      <button
        type="button"
        className={ACTION_BUTTON}
        data-testid="model-catalog-refresh-button"
        disabled={inFlight}
        onClick={() => void refresh()}
      >
        Refresh model windows
      </button>
      <p className={`${HELPER_TEXT} mt-density-hair`}>
        Downloads the public model list. It is used only when a tool does not report its context size.
      </p>
      {status !== undefined && (
        <p data-testid="model-catalog-list" className={`${HELPER_TEXT} mt-density-hair`}>
          {listLine(status)}
        </p>
      )}
      {isError && (
        <p data-testid="model-catalog-list-error" className={`${HELPER_TEXT} mt-density-hair`}>
          {status === undefined
            ? 'The state of the list could not be read.'
            : 'The state of the list could not be read again, so what is shown here may be out of date.'}
        </p>
      )}
      {outcome !== null && (
        <p data-testid="model-catalog-refresh-status" role="status" className={`${HELPER_TEXT} mt-density-hair`}>
          {outcome}
        </p>
      )}
      {status !== undefined && status.unknownModels.length > 0 && (
        <details data-testid="model-catalog-unknown" className={`${HELPER_TEXT} mt-density-hair`}>
          <summary>{plural(status.unknownModels.length, 'model')} without a known context size</summary>
          <ul>
            {status.unknownModels.map(({ harness, model }) => (
              <li key={`${harness} ${model}`}>
                {harness}: {model}
              </li>
            ))}
          </ul>
        </details>
      )}
    </div>
  )
}
