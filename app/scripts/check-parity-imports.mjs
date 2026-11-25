// Fails (exit 1) when a script the parity group runs imports something a bare runner could not resolve.
//
// See app/scripts/lib/parity-imports.mjs for the rule and why it is gated rather than written down. This file
// only gathers the filesystem facts and hands them over, so the judgement is unit-tested in
// app/src/__tests__/parityImports.test.ts rather than reachable only by arranging a checkout.
//
// Run via `npm run workflows:check` — first, because it decides whether the checks after it can run at all.
import { readFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { findParityImportViolations } from './lib/parity-imports.mjs'

const appRoot = join(dirname(fileURLToPath(import.meta.url)), '..')
const repoRoot = join(appRoot, '..')

const readIfPresent = (path) => {
  try {
    return readFileSync(join(appRoot, path), 'utf8')
  } catch {
    // Absent and unreadable are the same failure to the caller: the runner would not execute it either way.
    return null
  }
}

const failures = findParityImportViolations({
  checkScript: readFileSync(join(repoRoot, 'scripts', 'check.ps1'), 'utf8'),
  packageJson: JSON.parse(readFileSync(join(appRoot, 'package.json'), 'utf8')),
  readFile: readIfPresent,
})

if (failures.length > 0) {
  console.error(`Parity import check failed — ${failures.length} issue(s):`)
  for (const failure of failures) {
    console.error(`  ${failure}`)
  }
  console.error(
    '\nThe parity group runs with no `npm ci`, so a dependency import resolves on a developer machine' +
      '\nand fails on the runner. That has now shipped twice. Use a node: builtin, or read the file' +
      '\ntextually the way check-workflow-rules.mjs does.',
  )
  process.exit(1)
}

console.log(
  'Parity import check passed — every script the parity group runs resolves without node_modules.',
)
