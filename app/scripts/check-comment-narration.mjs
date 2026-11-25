// Fails (exit 1) when a code comment narrates the sequence of changes. See app/scripts/lib/comment-narration.mjs
// for the two phrases, their exclusions, and why a third is left out.
//
// Run via `npm run docs:check`.
import { execFileSync } from 'node:child_process'
import { readFileSync } from 'node:fs'
import { join, dirname } from 'node:path'
import { fileURLToPath } from 'node:url'
import { findNarration } from './lib/comment-narration.mjs'

const repoRoot = join(dirname(fileURLToPath(import.meta.url)), '..', '..')

/** Where code lives. Prose trees (`docs/`, the Markdown files) are held to the same rule by review. */
const SCOPES = [
  'src',
  'tests',
  'app/src',
  'app/electron',
  'app/scripts',
  'app/smoke',
  'scripts',
  '.github',
]

// Asking git for the list rather than walking the disk keeps build output and installed packages out by
// construction. `--others --exclude-standard` includes a new file that is not ignored, so it is held to the rule
// before it is committed rather than after.
const names = execFileSync(
  'git',
  ['ls-files', '--cached', '--others', '--exclude-standard', '--', ...SCOPES],
  { cwd: repoRoot, encoding: 'utf8' },
)
  .split('\n')
  .filter((name) => /\.(cs|ts|tsx|mjs|cjs|js|ps1|ya?ml)$/.test(name))

const files = names.map((name) => ({ name, text: readFileSync(join(repoRoot, name), 'utf8') }))
const failures = findNarration(files)

if (failures.length > 0) {
  console.error(
    `Comment narration check failed — ${failures.length} comment(s) recount history. State what is true now, or ` +
      'delete the comment; git log holds the history:',
  )
  for (const failure of failures) {
    console.error(`  ${failure}`)
  }
  process.exit(1)
}
console.log(`Comment narration check passed — ${files.length} files, no comment recounts history.`)
