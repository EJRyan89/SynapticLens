// Fails (exit 1) when the analyzer rules the build enforces and the rules the guidelines describe have drifted
// apart. See app/scripts/lib/rule-inventory.mjs for what is and is not checked, and why.
//
// Run via `npm run docs:check`.
import { readFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { findRuleDrift } from './lib/rule-inventory.mjs'

const repoRoot = join(dirname(fileURLToPath(import.meta.url)), '..', '..')
const read = (relative) => ({
  name: relative,
  text: readFileSync(join(repoRoot, relative), 'utf8'),
})

const failures = findRuleDrift({
  editorconfig: readFileSync(join(repoRoot, '.editorconfig'), 'utf8'),
  // The guidelines are the single source of truth for the rules, so they carry the complete inventory.
  inventoryDoc: read('docs/guidelines/coding-guidelines.md'),
  // CLAUDE.md summarises; it may name a subset, but every rule it names must be real.
  narrativeDocs: [read('CLAUDE.md')],
})

if (failures.length > 0) {
  console.error(`Rule inventory check failed — ${failures.length} issue(s):`)
  for (const failure of failures) {
    console.error(`  ${failure}`)
  }
  process.exit(1)
}
console.log('Rule inventory check passed — enforced rules and documented rules agree.')
