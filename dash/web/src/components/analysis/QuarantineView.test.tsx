// @vitest-environment happy-dom
// Quarantine detail renders the stored `rawPayload` contract
// (`GET /api/kyber/quarantine/:spanId` → `{ rawPayload, evidenceAvailable }`).
// Regression: the panel only read `payload`/`attributes`, so a row with a
// stored `rawPayload` wrongly reported no payload. Synthetic data only.

import { afterEach, describe, expect, it, vi } from 'vitest'
import { render as renderDom, screen, fireEvent, cleanup, waitFor, within } from '@testing-library/react'
import { QueryClientProvider } from '@tanstack/react-query'

import { QuarantineView } from './QuarantineView.js'
import { createTestQueryClient } from '../../test-utils/queryClient.js'

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('quarantine stored evidence (rawPayload contract)', () => {
  it('renders the complete stored rawPayload, including nested values', async () => {
    const stored = {
      spanId: 'synthetic-span-1',
      name: 'synthetic.operation',
      attributes: {
        'http.method': 'GET',
        nested: { level1: { level2: 'deep-value-42' } },
      },
      events: [{ name: 'synthetic-event', at: '2026-01-01T00:00:00Z' }],
    }
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => ({
        ok: true,
        status: 200,
        json: async () => ({
          span_id: 'synthetic-span-1',
          reason: 'unmapped-namespace',
          namespaces: ['synthetic.ns'],
          rawPayload: stored,
          evidenceAvailable: true,
        }),
      }) as Response),
    )
    renderDom(
      <QueryClientProvider client={createTestQueryClient()}>
        <QuarantineView
          entries={[{ spanId: 'synthetic-span-1', namespaces: ['synthetic.ns'], reason: 'unmapped-namespace', source: 'opencode' }]}
        />
      </QueryClientProvider>,
    )
    fireEvent.click(await screen.findByTestId('quarantine-row-button'))
    const payload = await screen.findByTestId('quarantine-detail-payload')
    expect(payload.textContent).toContain('synthetic.operation')
    expect(payload.textContent).toContain('deep-value-42')
    expect(payload.textContent).toContain('synthetic-event')
    expect(screen.queryByTestId('quarantine-detail-no-payload')).toBeNull()
  })

  it('states unavailable when the row has no stored evidence', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => ({
        ok: true,
        status: 200,
        json: async () => ({
          span_id: 'synthetic-span-old',
          reason: 'unmapped-namespace',
          observedNamespaces: ['served.ns'],
          rawPayload: null,
          evidenceAvailable: false,
        }),
      }) as Response),
    )
    renderDom(
      <QueryClientProvider client={createTestQueryClient()}>
        <QuarantineView
          entries={[{ spanId: 'synthetic-span-old', namespaces: ['synthetic.ns'], reason: 'unmapped-namespace', source: 'opencode' }]}
        />
      </QueryClientProvider>,
    )
    fireEvent.click(await screen.findByTestId('quarantine-row-button'))
    const detail = await screen.findByTestId('quarantine-detail')
    expect(await within(detail).findByTestId('quarantine-detail-no-payload')).toBeDefined()
    expect(screen.getByTestId('quarantine-detail-namespaces').textContent).toBe('served.ns')
    expect(screen.queryByTestId('quarantine-detail-payload')).toBeNull()
  })

  it.each([
    ['both keys null', { observedNamespaces: null, namespaces: null }, 'row.ns'],
    ['a number', { observedNamespaces: 42 }, 'row.ns'],
    ['an empty list', { observedNamespaces: [], namespaces: ['older.ns'] }, 'older.ns'],
    ['an empty list as JSON text', { observedNamespaces: '[]', namespaces: ['older.ns'] }, 'older.ns'],
    ['a list of null', { observedNamespaces: [null], namespaces: ['older.ns'] }, 'older.ns'],
    ['null as JSON text', { observedNamespaces: 'null', namespaces: ['older.ns'] }, 'older.ns'],
    ['only separators', { observedNamespaces: ' , ', namespaces: ['older.ns'] }, 'older.ns'],
    ['a list of blanks and no older key', { observedNamespaces: ['', ' '] }, 'row.ns'],
    ['an unusable new key beside a usable old one', { observedNamespaces: 42, namespaces: ['older.ns'] }, 'older.ns'],
  ])('falls back when the served namespaces are unusable (%s)', async (_label, served, expected) => {
    const detail = Promise.resolve({ evidenceAvailable: false, reason: 'served reason', ...served })
    vi.stubGlobal('fetch', vi.fn(async () => ({ ok: true, status: 200, json: () => detail }) as unknown as Response))
    renderDom(
      <QueryClientProvider client={createTestQueryClient()}>
        <QuarantineView entries={[{ spanId: 'ns-span', namespaces: ['row.ns'], reason: 'r', source: 'opencode' }]} />
      </QueryClientProvider>,
    )
    fireEvent.click(await screen.findByTestId('quarantine-row-button'))
    // The served reason shows that the detail arrived, so the namespaces are not the row's by default.
    await waitFor(() => expect(screen.getByTestId('quarantine-detail').textContent).toContain('served reason'))
    expect(screen.getByTestId('quarantine-detail-namespaces').textContent).toBe(expected)
  })

  it.each([
    ['a JSON-object string', '{"vendor":"x","n":1}'],
    ['an array holding an object', [{ vendor: 'x', n: 1 }]],
  ])('renders structured namespace values as JSON, never [object Object] (%s)', async (_label, namespaces) => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => ({
        ok: true,
        status: 200,
        json: async () => ({ namespaces, evidenceAvailable: false }),
      }) as Response),
    )
    renderDom(
      <QueryClientProvider client={createTestQueryClient()}>
        <QuarantineView entries={[{ spanId: 'ns-span', namespaces: ['a'], reason: 'r', source: 'opencode' }]} />
      </QueryClientProvider>,
    )
    fireEvent.click(await screen.findByTestId('quarantine-row-button'))
    await waitFor(() =>
      expect(screen.getByTestId('quarantine-detail-namespaces').textContent).toContain('"vendor":"x"'),
    )
    expect(screen.getByTestId('quarantine-detail-namespaces').textContent).not.toContain('[object Object]')
  })
})
