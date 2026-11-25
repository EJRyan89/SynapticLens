// Fails (exit 1) when a tracked file cites one of this repository's issues or pull requests by number. See
// app/scripts/lib/issue-refs.mjs for the two forms, the scope each is checked in, and why.
//
// Run via `npm run docs:check`.
import { execFileSync } from 'node:child_process'
import { readFileSync } from 'node:fs'
import { join, dirname } from 'node:path'
import { fileURLToPath } from 'node:url'
import { findIssueRefs } from './lib/issue-refs.mjs'

const repoRoot = join(dirname(fileURLToPath(import.meta.url)), '..', '..')

// Asking git for the list keeps build output and installed packages out by construction, and
// `--others --exclude-standard` holds a new file to the rule before it is committed rather than after.
const names = execFileSync('git', ['ls-files', '--cached', '--others', '--exclude-standard'], {
  cwd: repoRoot,
  encoding: 'utf8',
})
  .split('\n')
  .filter(Boolean)

// Every text file, because a labelled citation reads the same in any of them. A NUL byte marks a binary one, and
// check-binary-files.mjs is what makes that sound: a file with a NUL that is not declared binary fails there, so
// this skip cannot quietly take a source file out of the check.
const files = names
  .map((name) => ({ name, text: readFileSync(join(repoRoot, name), 'utf8') }))
  .filter((file) => !file.text.includes('\0'))
const failures = findIssueRefs(files)

if (failures.length > 0) {
  console.error(
    `Issue reference check failed — ${failures.length} citation(s) of this repository's issues or pull requests. ` +
      'Those numbers do not survive the move to the public repository; state the fact the number stood for:',
  )
  for (const failure of failures) {
    console.error(`  ${failure}`)
  }
  process.exit(1)
}
console.log(
  `Issue reference check passed — ${files.length} files, none cites an issue or pull request.`,
)
