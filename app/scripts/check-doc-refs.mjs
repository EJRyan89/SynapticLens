// Static doc-drift check for Markdown docs. Fails the build (exit 1) on the mechanical drift classes that a hand
// review misses — the ones that let ~37 stale `.js`/`.jsx` and renamed-file references accumulate before the
// remediation pass. Five checks, all offline (no network, unlike an external link-checker):
//
//   1. Backticked file paths must point at a real repo file.
//      - Repo-anchored paths — contain `/` and start with a known top-level dir (src/ app/ tests/ docs/ …) or are
//        a known root file. Must exist at that exact path.
//      - Bare source filenames — no `/`, ending in a source extension (.ts/.tsx/.cs/.cjs/.mjs/.jsx/.js/…). Their
//        basename must exist somewhere in the repo. This is what catches a `.jsx` ref to a file now named `.tsx`.
//      Tokens with placeholder characters (<>{}*…$? or whitespace) or an unanchored relative path (e.g. the
//      `./foo.js` import-specifier example) are skipped — they are illustrative, not references.
//   2. Relative Markdown links `[text](target)` must resolve to a real file (protects the docs restructure's
//      moves). External (http/mailto) links and bare `#anchor` fragments are skipped.
//   3. No absolute machine paths (`C:\Users\…`) may appear in a doc.
//   4. No tracked file may point a reader at `TODO.md` — the retired local backlog, absent from every clone.
//      Scoped by `git grep`, so it covers comments and workflows as well as prose; the files that state the
//      rule are exempt, with their reason each, in scripts/lib/todo-refs.mjs.
//   5. No doc may carry a hand-written review date — `git log` has when a file last changed. The rule and its
//      reasons are in scripts/lib/review-markers.mjs.
//
// Run via `npm run docs:check`. Regex-based, sufficient for prose that wraps paths in backticks.
import { execFileSync } from 'node:child_process'
import { readFileSync, readdirSync } from 'node:fs'
import { join, dirname, relative } from 'node:path'
import { fileURLToPath } from 'node:url'
import { findReviewMarkers } from './lib/review-markers.mjs'
import { findTodoRefViolations } from './lib/todo-refs.mjs'
import { WORKTREES_DIR, isOtherCheckout } from './lib/worktree-layout.mjs'

const here = dirname(fileURLToPath(import.meta.url))
const repoRoot = join(here, '..', '..')

// `release` and `publish` are packaging output: gitignored, absent from a fresh clone, and legitimately named in
// the docs (the installer path, the self-contained API folder). Without them this check passes only on a machine
// that has already packaged — it would have failed CI's very first run, which is how it was found.
const IGNORE_DIRS = new Set([
  'node_modules',
  'bin',
  'obj',
  'dist',
  '.git',
  'TestResults',
  'release',
  'publish',
  'coverage',
  // Playwright's smoke output: traces and snapshots, regenerated each run.
  'test-results',
  'playwright-report',
])
const TOP_DIRS = [
  'src/',
  'app/',
  'tests/',
  'docs/',
  '.github/',
  '.config/',
  '.claude/',
  '.codex/',
  '.agents/',
]
const ROOT_FILES = new Set([
  'openapi.json',
  'package.json',
  'tsconfig.json',
  'SynapticLens.slnx',
  'Directory.Build.props',
  'Directory.Packages.props',
  'global.json',
  '.editorconfig',
])
const PLACEHOLDER = /[<>{}*…$?\s]/

/**
 * Whether the walk descends into a directory. A task worktree nested in the hub is a checkout of its own: its
 * Markdown is another branch's work in progress, and indexing its files would let a reference resolve against a
 * file this checkout does not have.
 */
const walked = (dir, entry) =>
  !IGNORE_DIRS.has(entry.name) && !isOtherCheckout(join(dir, entry.name))

function walk(dir, onFile) {
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    if (entry.isDirectory()) {
      if (walked(dir, entry)) {
        walk(join(dir, entry.name), onFile)
      }
    } else {
      onFile(join(dir, entry.name))
    }
  }
}

// Index every real repo file and directory: full repo-relative paths (forward-slashed) + the set of file
// basenames. Directories are indexed too, so a token like `src/` or `tests/SynapticLens.Conformance.Tests`
// (a directory, not a file) resolves.
const realPaths = new Set()
const realDirs = new Set()
const realNames = new Set()
function index(dir) {
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    const full = join(dir, entry.name)
    const rel = relative(repoRoot, full).replaceAll('\\', '/')
    if (entry.isDirectory()) {
      if (!walked(dir, entry)) {
        continue
      }
      realDirs.add(rel)
      index(full)
    } else {
      realPaths.add(rel)
      realNames.add(entry.name)
    }
  }
}
index(repoRoot)

const failures = []

function checkDoc(file) {
  const rel = relative(repoRoot, file).replaceAll('\\', '/')
  const text = readFileSync(file, 'utf8')

  // 1. Backticked file-path references. Strip fenced code blocks first — their triple-backtick markers throw
  //    off inline-backtick pairing (a stray fence backtick would swallow a real token into a spaced span that
  //    then reads as a placeholder). Fenced blocks hold illustrative trees, not backticked references.
  const prose = text.replace(/```[\s\S]*?```/g, '')
  for (const [, token] of prose.matchAll(/`([^`]+)`/g)) {
    if (PLACEHOLDER.test(token)) {
      continue
    }
    if (token.includes('/')) {
      const path = token.replace(/^\.\//, '').replace(/\/$/, '')
      // A path under an ignored dir (bin/, obj/, …) is a build artifact the index can't see — legitimately
      // referenced (e.g. the apphost the app spawns) but unverifiable, so skip rather than flag it.
      if (path.split('/').some((seg) => IGNORE_DIRS.has(seg))) {
        continue
      }
      // The same holds for the task worktrees' home: gitignored, so absent from a clean clone until a tree is
      // created, yet named throughout the docs that describe the layout.
      if (path === WORKTREES_DIR || path.startsWith(`${WORKTREES_DIR}/`)) {
        continue
      }
      const anchored = TOP_DIRS.some((d) => path.startsWith(d)) || ROOT_FILES.has(path)
      if (anchored && !realPaths.has(path) && !realDirs.has(path)) {
        failures.push(`${rel}: \`${token}\` — no such file or directory`)
      }
    } else if (/^[^.][^/]*\.(js|jsx)$/.test(token)) {
      // Bare source filename with the two extensions that are stale-by-definition in a TS-only `src/`
      // (a `.jsx` or `.js` ref to a file now named `.tsx`/`.ts`). Real config files (eslint.config.js,
      // vite.config.js) exist and pass; a renamed module does not.
      if (!realNames.has(token)) {
        failures.push(`${rel}: \`${token}\` — no file by that name in the repo`)
      }
    }
  }

  // 2. Relative Markdown links must resolve. Only validate targets that look like a path (contain `/` or end
  //    in a file extension) — this skips external URLs, bare #anchors, and prose that incidentally contains
  //    `](…)` such as an HL7 timestamp format `[+-]ZZZZ`.
  const docDir = dirname(file)
  for (const [, target] of text.matchAll(/\]\(([^)]+)\)/g)) {
    if (/^(https?:|mailto:|#)/.test(target)) {
      continue
    }
    const path = target.split('#')[0].split('?')[0]
    if (path === '' || !(path.includes('/') || /\.[a-z]+$/.test(path))) {
      continue
    }
    const resolved = relative(repoRoot, join(docDir, path)).replaceAll('\\', '/')
    if (!realPaths.has(resolved) && !realDirs.has(resolved)) {
      failures.push(`${rel}: link [..](${target}) — target does not resolve`)
    }
  }

  // 3. No absolute machine paths. Require a real path segment after `Users\` (a word char), so a doc that
  //    *describes* this rule with an illustrative `C:\Users\…` or `C:\Users\...` doesn't trip it.
  for (const [, abs] of text.matchAll(/([A-Za-z]:\\Users\\\w[^\s`)]*)/g)) {
    failures.push(`${rel}: absolute path "${abs}" — use a repo-relative path`)
  }

  // 5. No review date.
  failures.push(...findReviewMarkers(rel, text))
}

walk(repoRoot, (file) => {
  if (file.endsWith('.md')) {
    checkDoc(file)
  }
})

// 4. Tracked references to `TODO.md`. `git grep` rather than the walk above, because the rule is about what a
//    *clone* holds and only git knows that — and because a dead pointer is no better in a code comment than in
//    prose. Exit status 1 means no matches, which is the passing case; anything else is a real git failure and
//    is left to throw. --untracked searches new files that are not ignored, so one is held to the rule
//    before it is committed rather than after.
function trackedTodoRefs() {
  let out
  try {
    out = execFileSync('git', ['grep', '--no-color', '--untracked', '-n', '-I', '-F', 'TODO.md'], {
      cwd: repoRoot,
      encoding: 'utf8',
    })
  } catch (error) {
    if (error.status === 1) {
      return []
    }
    throw error
  }
  return out
    .split('\n')
    .filter((line) => line.trim() !== '')
    .map((line) => {
      const [file, lineNumber] = line.split(':')
      return { file, line: lineNumber }
    })
}

failures.push(...findTodoRefViolations({ hits: trackedTodoRefs() }))

if (failures.length > 0) {
  console.error(`Doc check failed — ${failures.length} issue(s):`)
  for (const f of failures) {
    console.error(`  ${f}`)
  }
  process.exit(1)
}
console.log(
  'Doc check passed — backticked paths and relative links resolve; no absolute paths, no TODO.md pointers, no review dates.',
)
