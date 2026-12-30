#!/usr/bin/env node
// Rewrites slop-scan.baseline.json, the findings the advisory slop-scan check treats as known.
//
// The check compares a fresh scan with this file and reports only what is new or worse. Run this
// after fixing a finding, or to accept one on purpose. The raw report also carries the absolute
// path of the checkout and a score for every file; neither is needed to compare, so both are
// dropped, which keeps the file the same on every machine and its diff to the findings.
//
// Usage: npm run slop:baseline

import { execFileSync } from 'node:child_process'
import { writeFileSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath, pathToFileURL } from 'node:url'

const isObject = (value) => value !== null && typeof value === 'object' && !Array.isArray(value)

/** The report as the committed baseline keeps it. Refuses a report without real findings, which would erase it. */
export function toBaseline(report) {
  if (!Array.isArray(report?.findings) || !report.findings.every(isObject)) {
    throw new Error('slop-scan printed a report without a list of findings; the baseline was not changed')
  }
  return { ...report, rootDir: '.', files: [], directories: [], fileScores: [], directoryScores: [] }
}

function main() {
  const dash = resolve(dirname(fileURLToPath(import.meta.url)), '..')
  const scanner = join(dash, 'node_modules', 'slop-scan', 'bin', 'slop-scan.js')
  const output = execFileSync(process.execPath, [scanner, 'scan', dash, '--json'], {
    encoding: 'utf8',
    maxBuffer: 64 * 1024 * 1024,
  })
  const baseline = toBaseline(JSON.parse(output))
  writeFileSync(join(dash, 'slop-scan.baseline.json'), `${JSON.stringify(baseline, null, 2)}\n`)
  console.log(`slop-scan.baseline.json: ${baseline.findings.length} known findings`)
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) main()
