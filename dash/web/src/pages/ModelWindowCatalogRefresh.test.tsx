// @vitest-environment happy-dom
// Public model list control.
//
// The control moved with the panel split: it now lives in the Maintenance panel
// of `DashboardTools` (sizes the tools do not report are looked up in the list,
// so refreshing it is maintenance), and it is deliberately
// absent from the read-only Status panel. These cases mount the header tools
// and open the panel the control belongs in, so the wiring is pinned rather
// than the component in isolation.

import { afterEach, describe, expect, it, vi } from 'vitest'
import { screen, fireEvent, cleanup, waitFor, within } from '@testing-library/react'

import type { KyberCoverage } from '../lib/kyberApi.js'
import { renderDashboardTools } from '../test-utils/dashboardTools.js'

const COVERAGE: KyberCoverage = {
  refresh: {
    lastSuccessAt: '2026-10-01T10:00:00.000Z',
    lastFailure: null,
    inProgress: null,
    historyWeeks: 2,
    coveredFrom: '2026-09-17T10:00:00.000Z',
    coveredThrough: '2026-10-01T10:00:00.000Z',
  },
  ingest: { status: 'known', lastReceivedAt: null, sources: [] },
  quarantineByReason: [],
  checkpoints: [],
}

/** Stubs the panel host's reads plus the catalog refresh; every call is local. */
function stubToolsFetch(refresh: (path: string) => Response | Promise<Response> | undefined) {
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo) => {
      const path = String(input)
      const answer = await refresh(path)
      if (answer !== undefined) return answer
      if (path.includes('/api/kyber/model-catalog/refresh')) {
        return {
          ok: true,
          json: async () => ({
            rowCount: 2,
            lastRefreshAt: '2026-10-01T09:00:00.000Z',
            vendorsUpdated: [],
            derivedRebuildCount: 0,
          }),
        } as Response
      }
      if (path.includes('/api/kyber/coverage')) {
        return { ok: true, json: async () => COVERAGE } as Response
      }
      if (path.includes('/api/kyber/harnesses')) {
        return { ok: true, json: async () => ({ harnesses: [] }) } as Response
      }
      if (path.includes('/api/kyber/jobs')) {
        return {
          ok: true,
          json: async () => ({
            refresh: { state: 'idle', lastSuccessAt: null, lastFailure: null, nextDueAt: null },
            paused: false,
            storeGeneration: 1,
            hostedElsewhere: false,
          }),
        } as Response
      }
      if (path.includes('/api/kyber/settings')) {
        return {
          ok: true,
          json: async () => ({
            folderImportScheduled: false,
            jobsPaused: false,
            refreshCadenceMinutes: 5,
            receiverHosted: true,
          }),
        } as Response
      }
      return { ok: false, status: 404, json: async () => ({}) } as Response
    }),
  )
}

const STATUS = {
  rowCount: 4,
  lastRefreshAt: null,
  unknownModels: [{ harness: 'synth-tool', model: 'synth-model' }],
}

function answer(body: unknown): Response {
  return { ok: true, json: async () => body } as Response
}

/** Answers the list's state, and the given response to the refresh. */
function stubRefresh(refreshed: Response) {
  stubToolsFetch((path) => {
    if (path.endsWith('/api/kyber/model-catalog')) return answer(STATUS)
    return path.includes('/api/kyber/model-catalog/refresh') ? refreshed : undefined
  })
}

/** Opens the panel the control belongs in, and scopes queries to it. */
async function openMaintenance(): Promise<HTMLElement> {
  renderDashboardTools()
  fireEvent.click(await screen.findByTestId('dashboard-tools-maintenance-button'))
  const panel = await screen.findByTestId('dashboard-tools-panel')
  await within(panel).findByTestId('model-catalog-refresh-button')
  return panel
}

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('Refresh model windows control', () => {
  it('renders a Refresh model windows button in the Maintenance panel', async () => {
    stubToolsFetch(() => undefined)
    const panel = await openMaintenance()
    expect(within(panel).getByTestId('model-catalog-refresh-button').textContent).toBe(
      'Refresh model windows',
    )
  })

  it('is absent from the read-only Status panel', async () => {
    stubToolsFetch(() => undefined)
    renderDashboardTools()
    fireEvent.click(await screen.findByTestId('dashboard-tools-status-button'))
    const panel = await screen.findByTestId('dashboard-tools-panel')
    await within(panel).findByTestId('coverage-ingest-panel')
    expect(within(panel).queryByTestId('model-catalog-refresh-button')).toBeNull()
  })

  it('disables the button while refresh is in flight', async () => {
    let resolveRefresh: (value: Response) => void = () => {}
    const refreshPromise = new Promise<Response>((resolve) => {
      resolveRefresh = resolve
    })
    stubToolsFetch((path) =>
      path.includes('/api/kyber/model-catalog/refresh') ? refreshPromise : undefined,
    )

    const panel = await openMaintenance()
    const button = within(panel).getByTestId('model-catalog-refresh-button')
    expect(button).not.toBeDisabled()
    fireEvent.click(button)
    expect(button).toBeDisabled()

    resolveRefresh({
      ok: true,
      json: async () => ({
        rowCount: 3,
        lastRefreshAt: '2026-10-01T11:00:00.000Z',
        vendorsUpdated: ['synth-vendor-a'],
        derivedRebuildCount: 1,
      }),
    } as Response)

    await waitFor(() => expect(button).not.toBeDisabled())
  })

  it('shows the list in use and the models without a size before any refresh', async () => {
    stubToolsFetch((path) => (path.endsWith('/api/kyber/model-catalog') ? answer(STATUS) : undefined))

    const panel = await openMaintenance()

    expect((await within(panel).findByTestId('model-catalog-list')).textContent).toBe(
      '4 models listed, never refreshed since installation.',
    )
    const unknown = within(panel).getByTestId('model-catalog-unknown')
    expect(unknown.textContent).toContain('1 model without a known context size')
    expect(unknown.textContent).toContain('synth-tool: synth-model')
  })

  it('shows the new list and what was recalculated', async () => {
    stubRefresh(
      answer({
        rowCount: 5,
        lastRefreshAt: '2026-10-01T12:00:00.000Z',
        unknownModels: [],
        vendorsUpdated: ['litellm'],
        vendorsFailed: [],
        derivedRebuildCount: 1,
      }),
    )

    const panel = await openMaintenance()
    fireEvent.click(within(panel).getByTestId('model-catalog-refresh-button'))

    const status = await within(panel).findByTestId('model-catalog-refresh-status')
    expect(status.textContent).toBe('List updated. 1 session recalculated.')
    expect(within(panel).getByTestId('model-catalog-list').textContent).toBe(
      '5 models listed, last refreshed 2026-10-01T12:00:00.000Z.',
    )
    expect(within(panel).queryByTestId('model-catalog-unknown')).toBeNull()
  })

  it.each([
    ['timed_out', 'Not refreshed: the download took too long. The stored list was left as it was.'],
    ['<html>remote text</html>', 'Not refreshed: the download failed. The stored list was left as it was.'],
  ])('says why a download failed without rendering remote text (%s)', async (reason, expected) => {
    stubRefresh(answer({ ...STATUS, vendorsUpdated: [], vendorsFailed: [{ vendor: 'litellm', reason }], derivedRebuildCount: 0 }))

    const panel = await openMaintenance()
    fireEvent.click(within(panel).getByTestId('model-catalog-refresh-button'))

    expect((await within(panel).findByTestId('model-catalog-refresh-status')).textContent).toBe(expected)
  })

  it.each([
    [409, 'Another job is already running. Try again when it finishes. The stored list was left as it was.'],
    [403, 'KyberDash refused the refresh because it came from a browser page. The stored list was left as it was.'],
  ])('says why the refresh was refused (%i)', async (status, expected) => {
    stubRefresh({ ok: false, status, json: async () => ({ outcome: 'busy' }) } as Response)

    const panel = await openMaintenance()
    fireEvent.click(within(panel).getByTestId('model-catalog-refresh-button'))

    expect((await within(panel).findByTestId('model-catalog-refresh-status')).textContent).toBe(expected)
  })

  it('does not claim the list is unchanged when the refresh itself broke', async () => {
    stubRefresh({ ok: false, status: 500, json: async () => ({}) } as Response)

    const panel = await openMaintenance()
    fireEvent.click(within(panel).getByTestId('model-catalog-refresh-button'))

    expect((await within(panel).findByTestId('model-catalog-refresh-status')).textContent).toBe(
      'The refresh failed. See the KyberDash log for the cause.',
    )
  })
})
