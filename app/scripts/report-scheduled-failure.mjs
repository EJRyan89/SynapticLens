// Opens — or comments on — the tracking issue for a scheduled workflow run that did not succeed.
//
// **The signal a scheduled run otherwise has none of.** GitHub's only default is an email to the workflow's last
// committer, which is not visible in the repository: `monitoring.yml` was red for three days in August, and the
// first Mutation run to reach a runner was killed by its own timeout guard and sat unread for two.
//
// Presentation, not a check: it reports a run's outcome and asserts nothing about the code, so it can never fail
// a build for a mutation score. It exits non-zero only when it cannot do its own job, because a reporter that
// silently reports nothing is the same failure as the scheduled run nobody read.
//
// Usage: node report-scheduled-failure.mjs <workflow-name> <conclusion>
import { execFileSync } from 'node:child_process'

import {
  TRACKING_LABEL,
  findTrackingIssue,
  issueBody,
  issueTitle,
  repeatComment,
} from './lib/scheduled-failure.mjs'

const [workflow, conclusion] = process.argv.slice(2)
const repo = process.env.GITHUB_REPOSITORY
const runId = process.env.GITHUB_RUN_ID
const runAttempt = Number(process.env.GITHUB_RUN_ATTEMPT ?? '1')
const serverUrl = process.env.GITHUB_SERVER_URL ?? 'https://github.com'

if (!workflow || !conclusion || !repo || !runId) {
  console.error('usage: report-scheduled-failure.mjs <workflow-name> <conclusion>')
  console.error('GITHUB_REPOSITORY and GITHUB_RUN_ID must be set.')
  process.exit(1)
}

/** One line of `gh api --jq` output per result, so pagination needs no merging. */
function ghLines(path, jq) {
  const out = execFileSync('gh', ['api', path, '--paginate', '--jq', jq], {
    encoding: 'utf8',
    maxBuffer: 32 * 1024 * 1024,
  })
  return out.split('\n').filter((line) => line.trim())
}

/**
 * The same, for a filter ending in `@json`.
 *
 * **Kept separate from the raw form because `gh --jq` prints a bare string unquoted**, so a filter selecting
 * `.name` yields `Mutation Testing` and not `"Mutation Testing"` — parsing that as JSON throws. One helper doing
 * both would have to guess which shape it was handed.
 */
function ghObjects(path, jq) {
  return ghLines(path, jq).map((line) => JSON.parse(line))
}

/** POSTs a JSON body on stdin, so nothing here depends on shell quoting. */
function ghPost(path, body) {
  execFileSync('gh', ['api', path, '-X', 'POST', '--input', '-'], {
    input: JSON.stringify(body),
    encoding: 'utf8',
    stdio: ['pipe', 'inherit', 'inherit'],
  })
}

const runUrl = `${serverUrl}/${repo}/actions/runs/${runId}`

// **This attempt's jobs, not the run's**, because a re-run's earlier attempt is a different set and naming the
// wrong one sends a reader to a job that already passed. A null conclusion is the job doing the reporting, which
// is still in progress and must not name itself.
//
// **The one read this reporter survives losing.** The job names are the nicety; the report is the point, so a
// failure here must not take the whole signal down with it — that would be this change's own bug one level
// deeper. It reports `null` rather than an empty list, which the body renders as *could not be established*: a
// reader can then tell a broken lookup from a run with nothing to name.
//
// **The catch says it could not look, not why**, because it does not know: a 403 from a missing token scope and
// a bug in this file both land here, and the first version of this message asserted the API had failed when the
// real fault was local. The real error goes to stderr, which the job log keeps.
let failedJobs = null
try {
  failedJobs = ghLines(
    `repos/${repo}/actions/runs/${runId}/attempts/${runAttempt}/jobs?per_page=100`,
    '.jobs[] | select(.conclusion != null and .conclusion != "success") | .name',
  )
} catch (error) {
  console.error(`Could not establish this attempt's jobs; reporting without them. ${error}`)
}

const title = issueTitle(workflow)
const run = { workflow, conclusion, runUrl, runAttempt, failedJobs }

// `state=open` is this endpoint's default, and it is stated anyway: a closed tracking issue means someone
// judged the last failure dealt with, so a new one deserves a new issue rather than reopening that thread.
const open = ghObjects(
  `repos/${repo}/issues?state=open&per_page=100`,
  '.[] | {number, title, pull_request} | @json',
)
const existing = findTrackingIssue(open, title)

if (existing) {
  ghPost(`repos/${repo}/issues/${existing.number}/comments`, { body: repeatComment(run) })
  console.log(`Commented on #${existing.number}: ${title} (${conclusion}).`)
} else {
  ghPost(`repos/${repo}/issues`, { title, body: issueBody(run), labels: [TRACKING_LABEL] })
  console.log(`Opened: ${title} (${conclusion}).`)
}
