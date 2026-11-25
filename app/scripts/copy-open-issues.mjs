// Copies this repository's open issues to the public repository — `docs/reference/going-public.md`, setup step 4.
// The rules, the two passes and why each refusal exists are in lib/issue-copy.mjs; this file only reads from and
// writes to GitHub through `gh`.
//
// **A dry run is the default**, and is how the copy is checked before it happens: it prints every issue as it
// would be posted, with each new number as `#<new:N>`, then every pointer still needing an override. It exits 1
// while any remain, so the run that writes cannot start from a state the dry run did not show clean.
//
// Usage:
//   node app/scripts/copy-open-issues.mjs --from <owner/repo> [--to <owner/repo>] [--overrides <file>]
//   node app/scripts/copy-open-issues.mjs --from <owner/repo> --to <owner/repo> --state <file> \
//     [--overrides <file>] --apply
//
// `--overrides` is a JSON file of `{ "<old number>": [{ "find": "…", "replace": "…" }] }`, written by hand at the
// time of the move: each replacement turns a pointer into the fact it stood for. `--state` records which issues
// exist in the target and how far each got, so a run that stops is resumed by running the same command again.
import { execFileSync } from 'node:child_process'
import { existsSync, readFileSync, writeFileSync } from 'node:fs'
import { parseArgs } from 'node:util'

import { copyIssues, prepareCopy, previewCopy } from './lib/issue-copy.mjs'

const { values: args } = parseArgs({
  options: {
    from: { type: 'string' },
    to: { type: 'string' },
    state: { type: 'string' },
    overrides: { type: 'string' },
    apply: { type: 'boolean', default: false },
  },
})

if (!args.from || (args.apply && (!args.to || !args.state))) {
  console.error(
    'usage: copy-open-issues.mjs --from <owner/repo> [--to <owner/repo>] [--overrides <file>]',
  )
  console.error('       add --to, --state <file> and --apply to write.')
  process.exit(1)
}

/**
 * One line of `gh api --jq` output per result, so pagination needs no merging. `paginate: false` is for a query
 * that wants only its first page — with `per_page=1`, paginating would walk every item one request at a time.
 */
function ghLines(path, jq, { paginate = true } = {}) {
  const out = execFileSync('gh', ['api', path, ...(paginate ? ['--paginate'] : []), '--jq', jq], {
    encoding: 'utf8',
    maxBuffer: 64 * 1024 * 1024,
  })
  return out.split('\n').filter((line) => line.trim())
}

/** Sends a JSON body on stdin, so nothing here depends on shell quoting, and returns what `jq` selects. */
function ghSend(method, path, body, jq = '.') {
  return execFileSync('gh', ['api', path, '-X', method, '--input', '-', '--jq', jq], {
    input: JSON.stringify(body),
    encoding: 'utf8',
  }).trim()
}

function readIssues(repo) {
  const issues = ghLines(
    `repos/${repo}/issues?state=open&per_page=100`,
    '.[] | {number, title, body: (.body // ""), labels: [.labels[].name], author: .user.login, ' +
      'createdAt: .created_at, isPullRequest: (.pull_request != null), commentCount: .comments} | @json',
  ).map((line) => JSON.parse(line))
  return issues.map(({ commentCount, ...issue }) => ({
    ...issue,
    comments:
      commentCount === 0 || issue.isPullRequest
        ? []
        : ghLines(
            `repos/${repo}/issues/${issue.number}/comments?per_page=100`,
            '.[] | {author: .user.login, createdAt: .created_at, body: (.body // "")} | @json',
          ).map((line) => JSON.parse(line)),
  }))
}

/** The newest issue or pull request's number: issues and pull requests share one sequence. */
function highestNumber(repo) {
  const [newest] = ghLines(
    `repos/${repo}/issues?state=all&sort=created&direction=desc&per_page=1`,
    '.[0].number',
    { paginate: false },
  )
  return Number(newest)
}

function listLabels(repo) {
  return ghLines(`repos/${repo}/labels?per_page=100`, '.[].name')
}

const overrides = args.overrides ? JSON.parse(readFileSync(args.overrides, 'utf8')) : {}
const prepared = prepareCopy({
  issues: readIssues(args.from),
  highestNumber: highestNumber(args.from),
  sourceRepo: args.from,
  overrides,
})

if (!args.apply) {
  console.log(
    `Dry run: ${prepared.issues.length} issues from ${args.from}, oldest first. Nothing is written.\n`,
  )
  for (const preview of previewCopy(prepared, args.from)) {
    console.log(
      `=== #${preview.number} → #<new:${preview.number}> [${preview.labels.join(', ')}] ${preview.title}`,
    )
    console.log(preview.body)
    preview.comments.forEach((comment, i) => console.log(`--- comment ${i + 1}\n${comment}`))
    console.log('')
  }

  let refused = false
  if (args.to) {
    const existing = new Set(listLabels(args.to))
    const missing = [...new Set(prepared.issues.flatMap((issue) => issue.labels))].filter(
      (l) => !existing.has(l),
    )
    if (missing.length > 0) {
      refused = true
      console.log(`Labels missing from ${args.to}: ${missing.join(', ')}`)
    } else {
      console.log(`Every label the copy needs exists in ${args.to}.`)
    }
  } else {
    console.log('Labels not checked: no --to given.')
  }

  if (prepared.problems.length > 0) {
    refused = true
    console.log(`${prepared.problems.length} pointer(s) need an override before the copy can run:`)
    for (const problem of prepared.problems) console.log(`  ${problem}`)
  } else {
    console.log('No pointer needs an override.')
  }
  process.exit(refused ? 1 : 0)
}

const state = existsSync(args.state) ? JSON.parse(readFileSync(args.state, 'utf8')) : { issues: {} }
const to = args.to
await copyIssues({
  prepared,
  state,
  saveState: (s) => writeFileSync(args.state, `${JSON.stringify(s, null, 2)}\n`),
  sourceRepo: args.from,
  targetRepo: to,
  target: {
    listLabels: async () => listLabels(to),
    createIssue: async (issue) => Number(ghSend('POST', `repos/${to}/issues`, issue, '.number')),
    updateIssue: async (number, fields) => {
      ghSend('PATCH', `repos/${to}/issues/${number}`, fields)
    },
    createComment: async (number, body) => {
      ghSend('POST', `repos/${to}/issues/${number}/comments`, { body })
    },
  },
})
console.log(
  `Copied ${prepared.issues.length} issues from ${args.from} to ${to}. The map is in ${args.state}.`,
)
