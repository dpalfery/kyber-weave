import { describe, expect, it } from 'vitest'

// @ts-expect-error -- plain ESM script without type declarations
import { runScan, toBaseline } from './slop-baseline.mjs'

describe('toBaseline', () => {
  it.each([null, {}, { findings: null }, { findings: [null] }, { findings: [42] }])('refuses a report without a list of findings: %j', (report) => {
    expect(() => toBaseline(report)).toThrow('the baseline was not changed')
  })

  it('keeps the findings and drops what differs between machines', () => {
    const finding = { ruleId: 'defensive.empty-catch' }
    const report = { rootDir: '/home/someone/dash', findings: [finding], files: [1], directories: [1], fileScores: [1], directoryScores: [1] }

    expect(toBaseline(report)).toEqual({
      rootDir: '.',
      findings: [finding],
      files: [],
      directories: [],
      fileScores: [],
      directoryScores: [],
    })
  })
})

describe('runScan', () => {
  it('kills a scanner that never finishes', () => {
    let options: unknown
    runScan('/dash', (_command: string, _args: string[], given: unknown) => {
      options = given
      return ''
    })

    expect(options).toMatchObject({ timeout: 300_000, killSignal: 'SIGKILL' })
  })
})
