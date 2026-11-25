// Fails (exit 1) when an npm package is claimed by more than one Dependabot group or by none, when a scoped
// package's group is decided by a wildcard rather than by its exact name, when a lockstep pair would be raised
// in two pull requests or declares two different version ranges, or when a group names a package that is no
// longer a dependency.
//
// See app/scripts/lib/dependabot-groups.mjs for the rules and why they are what they are. This file only
// gathers the two files and hands them over, so the judgement is unit-tested in
// app/src/__tests__/dependabotGroups.test.ts rather than reachable only by arranging a repository.
//
// Run via `npm run workflows:check`.
import { readFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { findDependabotGroupDrift } from './lib/dependabot-groups.mjs'

const repoRoot = join(dirname(fileURLToPath(import.meta.url)), '..', '..')
const configText = readFileSync(join(repoRoot, '.github', 'dependabot.yml'), 'utf8')
const packageJson = JSON.parse(readFileSync(join(repoRoot, 'app', 'package.json'), 'utf8'))

const failures = findDependabotGroupDrift({ configText, packageJson })

if (failures.length > 0) {
  console.error(`Dependabot group check failed — ${failures.length} issue(s):`)
  for (const failure of failures) {
    console.error(`  ${failure}`)
  }
  console.error(
    '\nEvery dependency must be claimed by exactly one group in .github/dependabot.yml. Two claims mean' +
      '\nDependabot picks, and it does not pick the way this repo assumed: `eslint` was named first and' +
      '\nstill landed in the catch-all (2026-08-24). No claim means the package is raised on its own.' +
      '\n\nA scoped package must additionally be named exactly rather than left to a wildcard — `@vitest/*`' +
      '\ndid not claim `@vitest/coverage-v8` (2026-08-22), splitting it from `vitest`.' +
      '\n\nA lockstep pair must also declare one range in app/package.json. A group decides what' +
      '\nDependabot raises; the range decides what the next resolve may pick, and two that differ admit' +
      '\na mismatch no group prevents — `playwright` sat at `^1.56.1` against `^1.63.0`, every gate green.',
  )
  process.exit(1)
}

const declared = [
  ...Object.keys(packageJson.dependencies ?? {}),
  ...Object.keys(packageJson.devDependencies ?? {}),
]

console.log(
  `Dependabot group check passed — each of the ${declared.length} dependencies is claimed by exactly one ` +
    'group, so no lane depends on precedence, and both lockstep pairs share one group and one range.',
)
