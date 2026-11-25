// Fails (exit 1) when docs/reference/rejected.md points at a file that is gone, or quotes a phrase its source
// no longer contains.
//
// See app/scripts/lib/rejected-index.mjs for the rules and why they are what they are. This file only gathers
// the filesystem facts and hands them over, so the judgement is unit-tested in
// app/src/__tests__/rejectedIndex.test.ts rather than reachable only by arranging a documentation tree.
//
// Run via `npm run docs:check`.
import { readFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { findRejectedIndexDrift, parseRejectedIndex } from './lib/rejected-index.mjs'

const repoRoot = join(dirname(fileURLToPath(import.meta.url)), '..', '..')
const indexPath = join(repoRoot, 'docs', 'reference', 'rejected.md')

let indexText
try {
  indexText = readFileSync(indexPath, 'utf8')
} catch {
  console.error(
    'Rejected-alternatives check failed — docs/reference/rejected.md is missing or unreadable.',
  )
  process.exit(1)
}

const sources = {}
for (const row of parseRejectedIndex(indexText)) {
  if (row.source in sources) {
    continue
  }
  try {
    sources[row.source] = readFileSync(join(repoRoot, row.source), 'utf8')
  } catch {
    // Absent and unreadable are the same failure to a reader following the pointer.
    sources[row.source] = null
  }
}

const failures = findRejectedIndexDrift({ indexText, sources })

if (failures.length > 0) {
  console.error(`Rejected-alternatives check failed — ${failures.length} issue(s):`)
  for (const failure of failures) {
    console.error(`  ${failure}`)
  }
  process.exit(1)
}

console.log(
  `Rejected-alternatives check passed — ${parseRejectedIndex(indexText).length} recorded alternatives still quote their arguments.`,
)
