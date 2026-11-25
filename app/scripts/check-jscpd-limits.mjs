// Fails (exit 1) when a file the duplication scan should read is over a limit jscpd would silently skip it at.
// See app/scripts/lib/jscpd-limits.mjs for why the limits must be stated and every file must fit inside them.
//
// Run by `scripts/check.ps1`'s duplication group, as its own step ahead of the scan.
import { readdirSync, readFileSync } from 'node:fs'
import { dirname, extname, join, matchesGlob, relative, sep } from 'node:path'
import { fileURLToPath } from 'node:url'
import { findFilesBeyondLimits, readScanConfig, readScanRoots } from './lib/jscpd-limits.mjs'

const repoRoot = join(dirname(fileURLToPath(import.meta.url)), '..', '..')
const config = readScanConfig(readFileSync(join(repoRoot, '.jscpd.json'), 'utf8'))
const roots = readScanRoots(readFileSync(join(repoRoot, 'app', 'package.json'), 'utf8'))

if (roots === null) {
  config.problems.push('app/package.json\'s "duplication" script hands jscpd no roots to scan.')
}

if (config.problems.length > 0) {
  console.error(`jscpd limits check failed — ${config.problems.length} issue(s):`)
  for (const problem of config.problems) {
    console.error(`  ${problem}`)
  }
  process.exit(1)
}

// Measured by the same rule the scan applies: the script's roots, the extensions the formats imply, less the
// ignore globs — matched against the repo-relative path, which is how the globs are written. Node's `matchesGlob`
// does not let `**` match a dot-named file, so a few generated `obj/.NETCoreApp,…` files are measured though
// the scan skips them. That errs toward measuring more than jscpd reads, which can only fail spuriously, never
// pass a file the scan passes over.
const files = []
for (const root of roots) {
  for (const entry of readdirSync(join(repoRoot, root), { recursive: true, withFileTypes: true })) {
    if (!entry.isFile() || !config.extensions.includes(extname(entry.name))) {
      continue
    }

    const absolute = join(entry.parentPath, entry.name)
    const path = relative(repoRoot, absolute).split(sep).join('/')
    if (config.ignore.some((glob) => matchesGlob(path, glob))) {
      continue
    }

    const content = readFileSync(absolute)
    files.push({ path, lines: content.toString('utf8').split('\n').length, bytes: content.length })
  }
}

// Zero files measured is a guard that checked nothing, not a clean result: a root renamed out from under the
// config would otherwise pass here while the scan read nothing either.
if (files.length === 0) {
  console.error(`jscpd limits check failed — no files found under ${roots.join(', ')}.`)
  process.exit(1)
}

const failures = findFilesBeyondLimits(config, files)
if (failures.length > 0) {
  console.error(`jscpd limits check failed — ${failures.length} file(s) the scan would skip:`)
  for (const failure of failures) {
    console.error(`  ${failure}`)
  }
  console.error('Raise maxLines/maxSize in .jscpd.json, or split the file.')
  process.exit(1)
}

const largest = files.reduce((a, b) => (b.lines > a.lines ? b : a))
console.log(
  `jscpd limits check passed — ${files.length} files within maxLines ${config.maxLines} and maxSize ` +
    `${config.maxSize} bytes; the largest is ${largest.path} at ${largest.lines} lines.`,
)
