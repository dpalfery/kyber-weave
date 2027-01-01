// @vitest-environment happy-dom
// Text deletion is the operator's choice: off until they turn it on, with the number of
// days they picked sent in the same request.

import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClientProvider } from '@tanstack/react-query'

import { TextDeletionSetting } from './TextDeletionSetting.js'
import { createTestQueryClient } from '../../test-utils/queryClient.js'

const SETTINGS = {
  folderImportScheduled: false,
  jobsPaused: false,
  refreshCadenceMinutes: 5,
  receiverHosted: false,
  dashboardPort: 4747,
  textDeletionEnabled: false,
  textRetentionDays: 14,
}

/** An engine that keeps what it is sent; `putStatus` makes it refuse. */
function stubEngine(initial: Record<string, unknown> = SETTINGS, putStatus = 200): unknown[] {
  let stored = { ...initial }
  const puts: unknown[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (_url: string, init?: RequestInit) => {
      let status = 200
      if (init?.method === 'PUT') {
        const body = JSON.parse(String(init.body)) as Record<string, unknown>
        puts.push(body)
        status = putStatus
        if (status === 200) stored = { ...stored, ...body }
      }
      return { ok: status === 200, status, json: async () => (status === 200 ? stored : { error: 'refused' }) } as Response
    }),
  )
  return puts
}

function renderSetting() {
  return render(
    <QueryClientProvider client={createTestQueryClient()}>
      <TextDeletionSetting />
    </QueryClientProvider>,
  )
}

const daysField = async () => (await screen.findByTestId('text-deletion-days')) as HTMLInputElement
const button = (testId: string) => screen.getByTestId(testId) as HTMLButtonElement

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('TextDeletionSetting', () => {
  it('is off with 14 days suggested, and sends nothing by itself', async () => {
    const puts = stubEngine()
    renderSetting()

    expect((await daysField()).value).toBe('14')
    expect(screen.getByTestId('text-deletion-state').textContent).toBe('Off. No text is deleted.')
    expect(screen.queryByTestId('text-deletion-turn-off')).toBeNull()
    expect(puts).toEqual([])
  })

  it('turns on with the chosen days in one request', async () => {
    const puts = stubEngine()
    renderSetting()

    fireEvent.change(await daysField(), { target: { value: '30' } })
    expect(button('text-deletion-turn-on').textContent).toBe('Turn on and delete text after 30 days without activity')
    fireEvent.click(button('text-deletion-turn-on'))

    await waitFor(() =>
      expect(screen.getByTestId('text-deletion-state').textContent).toBe('On. The text of sessions with no activity for 30 days is deleted.'),
    )
    expect(puts).toEqual([{ textDeletionEnabled: true, textRetentionDays: 30 }])
  })

  it('changes the days while on, and only when they differ', async () => {
    const puts = stubEngine({ ...SETTINGS, textDeletionEnabled: true })
    renderSetting()

    const field = await daysField()
    expect(button('text-deletion-save-days').disabled).toBe(true)
    fireEvent.change(field, { target: { value: '1' } })
    fireEvent.click(button('text-deletion-save-days'))

    await waitFor(() =>
      expect(screen.getByTestId('text-deletion-state').textContent).toBe('On. The text of sessions with no activity for 1 day is deleted.'),
    )
    // Days only: a stale tab must not turn deletion back on.
    expect(puts).toEqual([{ textRetentionDays: 1 }])
  })

  it('turns off even while the field holds something that is not a number of days', async () => {
    const puts = stubEngine({ ...SETTINGS, textDeletionEnabled: true, textRetentionDays: 60 })
    renderSetting()

    fireEvent.change(await daysField(), { target: { value: 'soon' } })
    fireEvent.click(button('text-deletion-turn-off'))

    await waitFor(() => expect(screen.getByTestId('text-deletion-state').textContent).toBe('Off. No text is deleted.'))
    expect(puts).toEqual([{ textDeletionEnabled: false }])
  })

  it.each(['', '0', '-1', '1.5', '1e3', '3651', 'two'])('blocks %j before any request', async (value) => {
    const puts = stubEngine()
    renderSetting()

    fireEvent.change(await daysField(), { target: { value } })

    expect(screen.getByTestId('text-deletion-error').getAttribute('role')).toBe('alert')
    expect(button('text-deletion-turn-on').disabled).toBe(true)
    fireEvent.click(button('text-deletion-turn-on'))
    expect(puts).toEqual([])
  })

  it('says a refused save did not land, and keeps what was typed', async () => {
    stubEngine(SETTINGS, 400)
    renderSetting()

    fireEvent.change(await daysField(), { target: { value: '30' } })
    fireEvent.click(button('text-deletion-turn-on'))

    expect((await screen.findByTestId('text-deletion-save-error')).getAttribute('role')).toBe('alert')
    expect((await daysField()).value).toBe('30')
    expect(screen.getByTestId('text-deletion-state').textContent).toBe('Off. No text is deleted.')
  })

  it.each([
    ['an engine that does not have it', { textDeletionEnabled: undefined, textRetentionDays: undefined }],
    ['zero days', { textDeletionEnabled: true, textRetentionDays: 0 }],
    ['part of a day', { textDeletionEnabled: true, textRetentionDays: 1.5 }],
    ['too many days', { textDeletionEnabled: true, textRetentionDays: 3651 }],
  ])('says the setting is unknown for %s', async (_case, served) => {
    stubEngine({ ...SETTINGS, ...served })
    renderSetting()

    expect((await screen.findByTestId('text-deletion-unknown')).getAttribute('role')).toBe('alert')
    expect(screen.queryByTestId('text-deletion-days')).toBeNull()
  })
})
