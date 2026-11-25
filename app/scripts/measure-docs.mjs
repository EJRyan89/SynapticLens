// Prints the documentation set's figures. Reports, never fails — see lib/doc-metrics.mjs for why, and for the
// arithmetic, which is unit-tested in app/src/__tests__/docMetrics.test.ts.
//
// Run via `npm run docs:measure` (from `app/` or the repo root). Deliberately not a `check.ps1` group: nothing
// here is a verdict, and an inventory gate counting non-advisory steps would read it as one.
import { readFileSync, readdirSync } from 'node:fs'
import { dirname, join, relative, sep } from 'node:path'
import { fileURLToPath } from 'node:url'
import { measureAll } from './lib/doc-metrics.mjs'
import { isOtherCheckout } from './lib/worktree-layout.mjs'

const repoRoot = join(dirname(fileURLToPath(import.meta.url)), '..', '..')

/** Trees that hold no repository prose, or prose nobody maintains by hand. */
const UNWALKED = new Set([
  'node_modules',
  '.git',
  'dist',
  'release',
  'coverage',
  'publish',
  'obj',
  'bin',
])

/** Generated prose: measured by nobody, because a generator decides its shape. */
const GENERATED = new Set([
  'docs/reference/conformance-traceability.md',
  'docs/reference/supported-standards.md',
])

/** Codex adapter stubs are three lines of pointer and would only dilute the figures. */
const isAdapterStub = (path) => path.startsWith('.agents/')

function findMarkdown(dir) {
  const found = []
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    const full = join(dir, entry.name)
    if (entry.isDirectory()) {
      // A task worktree nested in the hub is another checkout, whose prose is not this one's to measure.
      if (!UNWALKED.has(entry.name) && !isOtherCheckout(full)) {
        found.push(...findMarkdown(full))
      }
    } else if (entry.name.endsWith('.md')) {
      found.push(full)
    }
  }
  return found
}

const documents = findMarkdown(repoRoot)
  .map((full) => relative(repoRoot, full).split(sep).join('/'))
  .filter((path) => !GENERATED.has(path) && !isAdapterStub(path))
  .sort()
  .map((path) => ({ path, text: readFileSync(join(repoRoot, path), 'utf8') }))

const { rows, total } = measureAll(documents)
const byBytes = [...rows].sort((a, b) => b.bytes - a.bytes)

const pad = (value, width) => String(value).padStart(width)

/** Keeps the columns aligned when a path is longer than its column, by dropping the middle rather than the
 *  filename — the tail is what identifies a provenance file, and the head is what groups it. */
const fit = (path, width) =>
  path.length <= width
    ? path.padEnd(width)
    : `${path.slice(0, width - 14)}…${path.slice(-12)}`.padEnd(width)
console.log('Documentation figures — reported, not gated.\n')
console.log(
  `${'file'.padEnd(44)}${pad('bytes', 8)}${pad('lines', 7)}${pad('rows', 6)}${pad('median', 8)}${pad('max', 7)}${pad('hist', 6)}`,
)
for (const row of byBytes) {
  console.log(
    `${fit(row.path, 44)}${pad(row.bytes, 8)}${pad(row.lines, 7)}${pad(row.tableRows || '', 6)}${pad(row.medianRow || '', 8)}${pad(row.maxRow || '', 7)}${pad(row.historyMarkers || '', 6)}`,
  )
}
console.log(
  `${'TOTAL'.padEnd(44)}${pad(total.bytes, 8)}${pad(total.lines, 7)}${pad(total.tableRows, 6)}${pad('', 8)}${pad('', 7)}${pad(total.historyMarkers, 6)}`,
)

// The two figures with a stated target, so the report says whether they are met rather than leaving arithmetic
// to the reader. The ceiling is the one gated elsewhere; the emphasis convention is not gated at all.
const guidance = rows.find((row) => row.path === 'CLAUDE.md')
if (guidance) {
  const ceiling = 32_768
  const headroom = ceiling - guidance.bytes
  const verdict = headroom >= 0 ? `${headroom} bytes under` : `${-headroom} bytes OVER`
  console.log(`\nCLAUDE.md against Codex's ${ceiling}-byte default: ${verdict}.`)
}
console.log(
  `Emphasis: ${total.italicStar} *italic* against ${total.italicUnderscore} _italic_ — the second is what Prettier writes.`,
)
console.log(
  `History markers: ${total.historyMarkers} — somewhere to look, not a defect count. A phrase quoted rather than used is excluded, but "a contract the backend no longer serves" reads the same as real narration and needs a reader to tell them apart.`,
)
