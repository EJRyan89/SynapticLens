// Fails (exit 1) when a documented mutation floor and the file that enforces it have drifted apart.
// See app/scripts/lib/mutation-floor.mjs for what is and is not checked, and why.
//
// Run via `npm run docs:check`.
import { readFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { findFloorDrift } from './lib/mutation-floor.mjs'

const repoRoot = join(dirname(fileURLToPath(import.meta.url)), '..', '..')
const read = (relative) => ({
  name: relative,
  text: readFileSync(join(repoRoot, relative), 'utf8'),
})

const failures = findFloorDrift({
  strykerConfig: readFileSync(
    join(repoRoot, 'tests/SynapticLens.Hl7.Core.Tests/stryker-config.json'),
    'utf8',
  ),
  checkScript: readFileSync(join(repoRoot, 'scripts/check.ps1'), 'utf8'),
  // design.md is where both numbers are argued from — the contrast between them is the point of the section —
  // so it is held to stating each one, and stating it correctly.
  inventoryDoc: read('docs/reference/design.md'),
  // CONTRIBUTING.md names `stryker-config.json` rather than repeating the number, which is the form to prefer.
  // It is read anyway so that a number appearing here later is held to the same source.
  narrativeDocs: [read('CONTRIBUTING.md')],
})

if (failures.length > 0) {
  console.error(`Mutation floor check failed — ${failures.length} issue(s):`)
  for (const failure of failures) {
    console.error(`  ${failure}`)
  }
  process.exit(1)
}
console.log(
  'Mutation floor check passed — the documented floors match the files that enforce them.',
)
