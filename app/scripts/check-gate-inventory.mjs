// Fails (exit 1) when the checks scripts/check.ps1 runs and the checks the docs describe have drifted apart.
// See app/scripts/lib/gate-inventory.mjs for what is and is not checked, and why.
//
// Run via `npm run docs:check`.
import { readFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { findGateDrift } from './lib/gate-inventory.mjs'

const repoRoot = join(dirname(fileURLToPath(import.meta.url)), '..', '..')
const read = (relative) => ({
  name: relative,
  text: readFileSync(join(repoRoot, relative), 'utf8'),
})

const failures = findGateDrift({
  checkScript: readFileSync(join(repoRoot, 'scripts/check.ps1'), 'utf8'),
  // §6 is where a contributor is sent before committing, so it carries the complete table and every verdict.
  inventoryDoc: read('CONTRIBUTING.md'),
  // The skill routes a symptom to a group, which is only useful if it knows every group. It states no verdicts.
  routingDocs: [read('.claude/skills/local-ci/SKILL.md')],
  // These summarise and may name any subset, but a group they name has to be real.
  narrativeDocs: [read('CLAUDE.md'), read('docs/guidelines/coding-guidelines.md')],
})

if (failures.length > 0) {
  console.error(`Check inventory drift — ${failures.length} issue(s):`)
  for (const failure of failures) {
    console.error(`  ${failure}`)
  }
  process.exit(1)
}
console.log('Check inventory passed — check.ps1 and the docs agree on what gates.')
