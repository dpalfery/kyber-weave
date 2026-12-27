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
import { fileURLToPath } from 'node:url'

const dash = resolve(dirname(fileURLToPath(import.meta.url)), '..')
const scanner = join(dash, 'node_modules', 'slop-scan', 'bin', 'slop-scan.js')
const output = execFileSync(process.execPath, [scanner, 'scan', dash, '--json'], {
  encoding: 'utf8',
  maxBuffer: 64 * 1024 * 1024,
})

const report = JSON.parse(output)
if (!Array.isArray(report.findings)) {
  throw new Error('slop-scan printed a report with no findings list; the baseline was not changed')
}
const baseline = {
  ...report,
  rootDir: '.',
  files: [],
  directories: [],
  fileScores: [],
  directoryScores: [],
}

writeFileSync(join(dash, 'slop-scan.baseline.json'), `${JSON.stringify(baseline, null, 2)}\n`)
console.log(`slop-scan.baseline.json: ${report.findings.length} known findings`)
