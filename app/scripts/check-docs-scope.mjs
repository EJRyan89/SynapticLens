// Fails (exit 1) when `ci.yml`'s documentation-only skip would leave prose unchecked — because nothing runs
// `check.ps1 -Group docs` any more, or because that group no longer holds the checks a Markdown change can
// break. See app/scripts/lib/docs-scope.mjs for both halves and why neither is visible in a diff.
//
// Run via `npm run workflows:check` (the `parity` group), which does no `npm ci` — so this imports nothing
// beyond node's builtins and its own sibling, and check-parity-imports.mjs holds it to that.
import { readFileSync, readdirSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { findDocsScopeViolations } from './lib/docs-scope.mjs'

const repoRoot = join(dirname(fileURLToPath(import.meta.url)), '..', '..')
const workflowDir = join(repoRoot, '.github', 'workflows')

const workflows = readdirSync(workflowDir)
  .filter((name) => name.endsWith('.yml') || name.endsWith('.yaml'))
  .map((name) => ({ name, text: readFileSync(join(workflowDir, name), 'utf8') }))

const failures = findDocsScopeViolations({
  workflows,
  checkScript: readFileSync(join(repoRoot, 'scripts', 'check.ps1'), 'utf8'),
})

if (failures.length > 0) {
  console.error(`Documentation scope check failed — ${failures.length} issue(s):`)
  for (const failure of failures) {
    console.error(`  ${failure}`)
  }
  process.exit(1)
}
console.log(
  'Documentation scope check passed — a documentation-only pull request still validates its prose.',
)
