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
import { randomUUID } from 'node:crypto'
import { closeSync, fsyncSync, lstatSync, openSync, renameSync, rmSync, writeFileSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath, pathToFileURL } from 'node:url'

const SCAN_TIMEOUT_MS = 5 * 60 * 1000

const isObject = (value) => value !== null && typeof value === 'object' && !Array.isArray(value)

/** The report as the committed baseline keeps it. Refuses a report without real findings, which would erase it. */
export function toBaseline(report) {
  if (!Array.isArray(report?.findings) || !report.findings.every(isObject)) {
    throw new Error('slop-scan printed a report without a list of findings; the baseline was not changed')
  }
  return { ...report, rootDir: '.', files: [], directories: [], fileScores: [], directoryScores: [] }
}

/** The scanner's JSON report for the tree. A hung scanner is killed. */
export function runScan(dash, run = execFileSync) {
  const scanner = join(dash, 'node_modules', 'slop-scan', 'bin', 'slop-scan.js')
  return run(process.execPath, [scanner, 'scan', dash, '--json'], {
    encoding: 'utf8',
    maxBuffer: 64 * 1024 * 1024,
    timeout: SCAN_TIMEOUT_MS,
    killSignal: 'SIGKILL',
  })
}

/** Replaces the baseline in one step, through a temp file, and refuses to write through a symlink. */
export function writeBaseline(path, text) {
  if (lstatSync(path, { throwIfNoEntry: false })?.isSymbolicLink()) {
    throw new Error(`${path} is a symlink; the baseline was not changed`)
  }

  const temp = `${path}.${randomUUID()}.tmp`
  const file = openSync(temp, 'wx')
  try {
    try {
      writeFileSync(file, text)
      fsyncSync(file)
    } finally {
      closeSync(file)
    }

    renameSync(temp, path)
  } finally {
    rmSync(temp, { force: true })
  }
}

function main() {
  const dash = resolve(dirname(fileURLToPath(import.meta.url)), '..')
  const baseline = toBaseline(JSON.parse(runScan(dash)))
  writeBaseline(join(dash, 'slop-scan.baseline.json'), `${JSON.stringify(baseline, null, 2)}\n`)
  console.log(`slop-scan.baseline.json: ${baseline.findings.length} known findings`)
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) main()
