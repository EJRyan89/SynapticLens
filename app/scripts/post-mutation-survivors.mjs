// Posts surviving mutants as inline pull-request review comments, and lists the rest in the run summary.
//
// Off by default: the `mutation-comments` job in ci.yml is gated on `vars.MUTATION_REVIEW_COMMENTS`, at job
// level rather than step level, so while the toggle is off the job never starts and the `pull-requests: write`
// scope it needs never materialises. Turning it on is `gh variable set MUTATION_REVIEW_COMMENTS --body true`,
// read at run time — no commit, no rebase, matching how RUN_DEPENDABOT_CI already works.
//
// Presentation, not a check: it asserts nothing about the code and cannot fail a build for a mutation score.
// It exits non-zero only when it cannot do its own job, because a poster that silently posts nothing is the
// same failure as the mutation gate that silently tested nothing.
//
// Usage: node post-mutation-survivors.mjs <mutation-report.json> <pr-number>
import { execFileSync } from 'node:child_process'
import { appendFileSync, readFileSync } from 'node:fs'
import {
  changedLinesFromPatch,
  selectSurvivors,
  SURVIVOR_MARKER,
} from './lib/mutation-survivors.mjs'

const [reportPath, prNumber] = process.argv.slice(2)
const repo = process.env.GITHUB_REPOSITORY

if (!reportPath || !prNumber || !repo) {
  console.error('usage: post-mutation-survivors.mjs <mutation-report.json> <pr-number>')
  console.error('GITHUB_REPOSITORY must be set.')
  process.exit(1)
}

/** `gh api` returning one JSON value per line, so pagination needs no merging. */
function ghLines(path, jq) {
  const out = execFileSync('gh', ['api', path, '--paginate', '--jq', jq], {
    encoding: 'utf8',
    maxBuffer: 32 * 1024 * 1024,
  })
  return out
    .split('\n')
    .filter((line) => line.trim())
    .map((line) => JSON.parse(line))
}

// The report's file keys are absolute paths from the checkout that produced it. Both jobs check out to
// GITHUB_WORKSPACE, so that is the root to make them relative to.
const repoRoot = process.env.GITHUB_WORKSPACE ?? process.cwd()
const report = JSON.parse(readFileSync(reportPath, 'utf8'))

const changedLines = {}
for (const file of ghLines(
  `repos/${repo}/pulls/${prNumber}/files`,
  '.[] | {filename, patch} | @json',
)) {
  changedLines[file.filename] = changedLinesFromPatch(file.patch)
}

const { inline, summarised, total } = selectSurvivors({ report, repoRoot, changedLines })

// **De-duplicate against what is already there.** A re-run re-posts otherwise, and a review that grows a
// duplicate set every time is one people mute — which defeats the point of surfacing anything.
const existing = new Set(
  ghLines(`repos/${repo}/pulls/${prNumber}/comments`, '.[] | {path, line, body} | @json')
    .filter((comment) => (comment.body ?? '').includes(SURVIVOR_MARKER))
    .map((comment) => `${comment.path}:${comment.line}`),
)
const fresh = inline.filter((survivor) => !existing.has(`${survivor.path}:${survivor.line}`))

if (fresh.length > 0) {
  const review = {
    event: 'COMMENT',
    body:
      `**${total} mutant${total === 1 ? '' : 's'} survived this diff.** ` +
      `${fresh.length} ${fresh.length === 1 ? 'is' : 'are'} on changed lines and commented inline below; ` +
      'the rest are in the run summary, because GitHub only accepts a review comment on a line the diff ' +
      'touches.',
    comments: fresh.map((survivor) => ({
      path: survivor.path,
      line: survivor.line,
      side: 'RIGHT',
      body: survivor.body,
    })),
  }
  execFileSync(
    'gh',
    ['api', `repos/${repo}/pulls/${prNumber}/reviews`, '-X', 'POST', '--input', '-'],
    {
      input: JSON.stringify(review),
      encoding: 'utf8',
      stdio: ['pipe', 'inherit', 'inherit'],
    },
  )
}

console.log(
  `${total} survivor(s): ${inline.length} on changed lines (${fresh.length} newly commented), ` +
    `${summarised.length} summarised.`,
)

if (process.env.GITHUB_STEP_SUMMARY && summarised.length > 0) {
  const byFile = new Map()
  for (const survivor of summarised) {
    byFile.set(survivor.path, [...(byFile.get(survivor.path) ?? []), survivor])
  }
  const md = [
    `### ${summarised.length} surviving mutant(s) off the changed lines`,
    '',
    'These are in files this diff touched, on lines it did not, so GitHub will not take a review comment on',
    'them. Listed rather than dropped.',
    '',
  ]
  for (const [path, rows] of [...byFile].sort((a, b) => b[1].length - a[1].length)) {
    md.push(`**${path}** (${rows.length})`, '')
    for (const row of rows.slice(0, 10)) {
      md.push(`- \`:${row.line}\` ${row.mutatorName} -> \`${row.replacement}\``)
    }
    if (rows.length > 10) {
      md.push(`- ...and ${rows.length - 10} more`)
    }
    md.push('')
  }
  appendFileSync(process.env.GITHUB_STEP_SUMMARY, md.join('\n'), 'utf8')
}
