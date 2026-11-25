// Fails (exit 1) when the documentation or a code comment records how long something took. See
// app/scripts/lib/execution-times.mjs for the shapes it reads, what passes, and why the decision records are exempt.
//
// Run via `npm run docs:check`.
import { execFileSync } from 'node:child_process'
import { readFileSync } from 'node:fs'
import { join, dirname } from 'node:path'
import { fileURLToPath } from 'node:url'
import { findExecutionTimes } from './lib/execution-times.mjs'

const repoRoot = join(dirname(fileURLToPath(import.meta.url)), '..', '..')

/**
 * Where code lives, read through its comments. Markdown is read wherever it is. `app` whole rather than its
 * subtrees, so its root configuration files are read too — git already leaves out `node_modules` and build output.
 */
const CODE_SCOPES = ['src', 'tests', 'app', 'scripts', '.github']

// Asking git keeps build output and installed packages out by construction, and `--others --exclude-standard`
// holds a new file to the rule before it is committed.
const listed = (pathspecs) =>
  execFileSync(
    'git',
    ['ls-files', '--cached', '--others', '--exclude-standard', '--', ...pathspecs],
    {
      cwd: repoRoot,
      encoding: 'utf8',
    },
  )
    .split('\n')
    .filter(Boolean)

const names = [
  ...listed(['*.md']),
  ...listed(CODE_SCOPES).filter((name) => /\.(cs|ts|tsx|mjs|cjs|js|ps1|ya?ml)$/.test(name)),
]

const files = [...new Set(names)].map((name) => ({
  name,
  text: readFileSync(join(repoRoot, name), 'utf8'),
}))
const failures = findExecutionTimes(files)

if (failures.length > 0) {
  console.error(
    `Execution-time check failed — ${failures.length} recorded run time(s). State the decision without the ` +
      'figure; a dated one belongs in an ADR:',
  )
  for (const failure of failures) {
    console.error(`  ${failure}`)
  }
  process.exit(1)
}
console.log(`Execution-time check passed — ${files.length} files, no recorded run times.`)
