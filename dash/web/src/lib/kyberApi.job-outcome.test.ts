// The import and refresh routes answer with the job's outcome, not an empty
// 2xx. The client must hand that outcome back so the panel can say what really
// happened: a 2xx body without a known outcome is a broken reply, not success.

import { afterEach, describe, expect, it, vi } from 'vitest'

import { importKyberHistory, requestKyberRefresh } from './kyberApi.js'
import { stubJsonFetch } from '../test-utils/stubFetch.js'

afterEach(() => {
  vi.unstubAllGlobals()
})

describe('importKyberHistory', () => {
  it('resolves to the succeeded outcome the host reports', async () => {
    stubJsonFetch(200, { outcome: 'succeeded', failedUnits: 0 })

    await expect(importKyberHistory({ weeks: 1 })).resolves.toEqual({
      outcome: 'succeeded',
      failedUnits: 0,
    })
  })

  it('resolves to the partial outcome with the count of failed source units', async () => {
    stubJsonFetch(200, { outcome: 'partial', failedUnits: 3 })

    await expect(importKyberHistory({ weeks: 4 })).resolves.toEqual({
      outcome: 'partial',
      failedUnits: 3,
    })
  })

  it('rejects a 2xx reply that carries no known outcome', async () => {
    stubJsonFetch(202, {})

    await expect(importKyberHistory({ weeks: 1 })).rejects.toThrow()
  })
})

describe('a job answer whose outcome and count contradict each other', () => {
  it.each([
    ['succeeded', 2, { outcome: 'partial', failedUnits: 2 }],
    ['partial', 0, { outcome: 'partial', failedUnits: null }],
  ])('is never read as complete (%s, %i)', async (outcome, failedUnits, expected) => {
    stubJsonFetch(200, { outcome, failedUnits })

    await expect(importKyberHistory({ weeks: 1 })).resolves.toEqual(expected)
  })
})

describe('a job answer with a count that cannot be one', () => {
  it.each([-1, 1.5, '2', null, undefined])('keeps the outcome and has no count (%s)', async (failedUnits) => {
    stubJsonFetch(200, { outcome: 'partial', failedUnits })

    await expect(importKyberHistory({ weeks: 1 })).resolves.toEqual({ outcome: 'partial', failedUnits: null })
  })
})

describe('requestKyberRefresh', () => {
  it('resolves to the partial outcome with the count of failed source units', async () => {
    stubJsonFetch(200, { outcome: 'partial', failedUnits: 2 })

    await expect(requestKyberRefresh('web')).resolves.toEqual({
      outcome: 'partial',
      failedUnits: 2,
    })
  })

  it('rejects a 2xx reply that carries no known outcome', async () => {
    stubJsonFetch(200, { outcome: 'maybe' })

    await expect(requestKyberRefresh('web')).rejects.toThrow()
  })
})
