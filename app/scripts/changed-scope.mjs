// Reports what a pull request's diff lets CI narrow to, as `docs_only`, `no_csharp` and `mutation_toolchain` on
// GITHUB_OUTPUT: whether documentation alone changed, whether there is any C# to mutate, and whether the change
// reaches the mutation run's own tooling. The decisions themselves are in lib/changed-scope.mjs and are
// unit-tested; this file only obtains the diff.
//
// Usage: node app/scripts/changed-scope.mjs <base-ref>
//
// Called with no base ref — a push to main, where there is no pull request to compare against — it answers
// false, because "run everything" is the right answer when there is nothing to narrow against. Every failure
// here answers false for the same reason: a filter that cannot read the diff must not be the thing that
// silently skips the smoke suite.
import { execFileSync } from 'node:child_process'
import { appendFileSync } from 'node:fs'
import { hasNoCSharp, isDocsOnly, touchesMutationToolchain } from './lib/changed-scope.mjs'

function changedPaths(base) {
  // Three dots: the diff from the merge base, so commits that landed on main meanwhile are not counted as this
  // branch's changes. Requires unshallow history, which the workflow arranges with fetch-depth: 0.
  const out = execFileSync('git', ['diff', '--name-only', `${base}...HEAD`], { encoding: 'utf8' })
  return out.split('\n')
}

let docsOnly = false
let noCSharp = false
let mutationToolchain = false
let reason = 'no base ref given, so nothing to narrow against'

if (process.argv[2]) {
  const base = process.argv[2]
  try {
    const paths = changedPaths(base)
    docsOnly = isDocsOnly(paths)
    noCSharp = hasNoCSharp(paths)
    mutationToolchain = touchesMutationToolchain(paths)
    const listed = paths.filter((p) => p.trim() !== '')
    reason = docsOnly
      ? `${listed.length} changed path(s), all documentation`
      : `${listed.length} changed path(s), not all documentation`
  } catch (error) {
    docsOnly = false
    noCSharp = false
    mutationToolchain = false
    reason = `could not read the diff against ${base} (${error.message.split('\n')[0]})`
  }
}

console.log(
  `docs_only=${docsOnly} no_csharp=${noCSharp} mutation_toolchain=${mutationToolchain} — ${reason}`,
)

if (process.env.GITHUB_OUTPUT) {
  appendFileSync(
    process.env.GITHUB_OUTPUT,
    `docs_only=${docsOnly}\nno_csharp=${noCSharp}\nmutation_toolchain=${mutationToolchain}\n`,
  )
}
