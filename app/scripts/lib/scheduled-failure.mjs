// Decides what a failed scheduled run says and where it lands: one tracking issue per workflow, reopened by
// comment rather than duplicated.
//
// **A scheduled run has no reader.** GitHub's only default signal is an email to the workflow's last committer,
// which is not visible in the repository — so a red scheduled workflow is discovered by accident, if at all.
// `monitoring.yml` was red for three days in August, and the first Mutation run to reach a runner was killed by
// its own timeout guard and sat unread for two.
//
// **The title is the dedupe key, so it carries nothing that varies between runs.** A run number or a date in it
// would open a fresh issue every month and turn the signal back into noise.
//
// Pure: every GitHub fact arrives as an argument, so the rules are unit-tested without a live run or a live
// repository. Same arrangement as mutation-survivors.mjs and dependabot-groups.mjs.

/**
 * The label a report is opened with. The backlog is issues too, filtered by label, and a report is not planned
 * work: without its own label it would sit in every backlog view looking like it was.
 */
export const TRACKING_LABEL = 'scheduled-failure'

/** The one issue title this reporter maintains for a workflow. */
export function issueTitle(workflowName) {
  return `Scheduled run failed: ${workflowName}`
}

/**
 * The open tracking issue among what `GET /repos/{repo}/issues` returned, or undefined when there is none.
 *
 * **Pull requests are filtered out, and that is not tidiness.** That endpoint returns pull requests alongside
 * issues — they are distinguished only by carrying a `pull_request` key — so a branch opened to fix the failure
 * produces a pull request that can hold this exact title, and commenting the report onto it would file it where
 * nobody is looking for it.
 *
 * The match is exact rather than a prefix: a follow-up issue whose title merely starts with this one is a
 * different thread, and absorbing it would hide both.
 */
export function findTrackingIssue(issues, title) {
  return issues.find((issue) => !issue.pull_request && issue.title === title)
}

/**
 * What the conclusion means in a sentence.
 *
 * **`cancelled` is the interesting one.** A job killed by `timeout-minutes` concludes `cancelled`, not `failed`,
 * so this is the wording the run that prompted all of this actually produces — and reading it as anything
 * resembling a pass is the failure mode worth spelling out.
 */
function describeConclusion(conclusion) {
  if (conclusion === 'failure') return 'The job failed.'
  if (conclusion === 'cancelled') {
    return (
      'The job concluded `cancelled` — it exceeded its `timeout-minutes` guard, or someone cancelled it ' +
      'by hand.'
    )
  }
  return `The job concluded \`${conclusion}\`.`
}

/**
 * The run's own facts, as a list. The conclusion appears verbatim as well as in prose above, because the
 * sentence is for a reader and the raw value is what a later reader greps for.
 *
 * **`null` and `[]` are different answers and are rendered differently.** `null` is the caller saying it could
 * not look, and `[]` is it having looked and found nothing, which given a non-successful dependency means the
 * filter is wrong. Collapsing the two would let a broken lookup read as a run with no failing jobs, which is the
 * shape `code-review.md` names under *never let `catch` substitute an empty collection*.
 *
 * **It points at the log rather than naming a cause.** A missing token scope and a bug in the caller both
 * produce `null`, and a line asserting which one turns the second into a phantom of the first.
 */
function runFacts({ conclusion, runUrl, runAttempt, failedJobs }) {
  const facts = [`- Run: ${runUrl} (attempt ${runAttempt})`, `- Conclusion: \`${conclusion}\``]
  if (failedJobs === null) {
    facts.push("- Did not succeed: could not be established — see the reporting job's log")
  } else if (failedJobs.length > 0) {
    facts.push(`- Did not succeed: ${failedJobs.join(', ')}`)
  }
  return facts.join('\n')
}

/** The body of the issue opened the first time a workflow's scheduled run stops succeeding. */
export function issueBody({ workflow, conclusion, runUrl, runAttempt, failedJobs }) {
  return [
    `The scheduled **${workflow}** run did not succeed.`,
    '',
    describeConclusion(conclusion),
    '',
    runFacts({ conclusion, runUrl, runAttempt, failedJobs }),
    '',
    'A scheduled run has no reader, so this issue is the signal. Close it once the workflow is green again —',
    'a further failure while it is open is added here as a comment rather than opened as a second issue.',
  ].join('\n')
}

/** What gets added to the tracking issue when it is already open. */
export function repeatComment({ conclusion, runUrl, runAttempt, failedJobs }) {
  return [
    `Still failing. ${describeConclusion(conclusion)}`,
    '',
    runFacts({ conclusion, runUrl, runAttempt, failedJobs }),
  ].join('\n')
}
