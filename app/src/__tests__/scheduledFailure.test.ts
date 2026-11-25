import { describe, it, expect } from 'vitest'
import {
  TRACKING_LABEL,
  findTrackingIssue,
  issueBody,
  issueTitle,
  repeatComment,
} from '../../scripts/lib/scheduled-failure.mjs'

// What this guards is a reporter that reports the wrong thing, or nothing, on the one run nobody is watching.
// The monthly Mutation run was killed by its own timeout guard on 2026-09-01 and sat unread for two days; this
// lib decides what gets written and where it lands, so its two ways of being wrong are a report that misreads a
// conclusion and a lookup that attaches the report to the wrong thing.
//
// Every expectation is an independent literal: nothing here imports the strings under test, so a test cannot
// agree with a mistake by sharing its source.

const run = {
  workflow: 'Mutation',
  conclusion: 'cancelled',
  runUrl: 'https://github.com/o/r/actions/runs/1',
  runAttempt: 1,
  failedJobs: ['Mutation Testing'],
}

describe('issueTitle', () => {
  it('is one stable title per workflow, which is what makes it the dedupe key', () => {
    expect(issueTitle('Mutation')).toBe('Scheduled run failed: Mutation')
    expect(issueTitle('Monitoring')).toBe('Scheduled run failed: Monitoring')
  })

  it('carries nothing that varies between runs, so a second failure finds the first issue', () => {
    // A run number, a date or a conclusion in the title would make every failure a new issue, which is the
    // shape this whole lookup exists to avoid.
    expect(issueTitle('Mutation')).not.toMatch(/\d/)
  })
})

describe('TRACKING_LABEL', () => {
  // The backlog is issues too, filtered by label, so a report carrying none would sit in every backlog view as
  // if it were planned work. The name is the one the repository's label set defines.
  it('is the label the repository reserves for scheduled-run reports', () => {
    expect(TRACKING_LABEL).toBe('scheduled-failure')
  })
})

describe('findTrackingIssue', () => {
  it('finds the open issue whose title matches exactly', () => {
    const found = findTrackingIssue(
      [
        { number: 4, title: 'Something else' },
        { number: 9, title: 'Scheduled run failed: Mutation' },
      ],
      'Scheduled run failed: Mutation',
    )

    expect(found?.number).toBe(9)
  })

  it('ignores a pull request, which the issues endpoint returns alongside issues', () => {
    // GitHub's /issues endpoint returns pull requests too — they carry a `pull_request` key and nothing else
    // distinguishes them. A branch named for the failure produces a pull request with this exact title, and
    // commenting the report onto it would put it where nobody is looking for it.
    const found = findTrackingIssue(
      [
        { number: 12, title: 'Scheduled run failed: Mutation', pull_request: { url: 'x' } },
        { number: 13, title: 'Scheduled run failed: Mutation' },
      ],
      'Scheduled run failed: Mutation',
    )

    expect(found?.number).toBe(13)
  })

  it('does not match a title that merely contains the tracking title', () => {
    const found = findTrackingIssue(
      [{ number: 3, title: 'Scheduled run failed: Mutation — follow-up' }],
      'Scheduled run failed: Mutation',
    )

    expect(found).toBeUndefined()
  })

  it('returns undefined when nothing matches, so the caller opens rather than guesses', () => {
    expect(findTrackingIssue([], 'Scheduled run failed: Mutation')).toBeUndefined()
  })
})

describe('issueBody', () => {
  it('names a cancelled conclusion as a timeout or a hand cancellation, never as anything like a pass', () => {
    const body = issueBody(run)

    expect(body).toContain('`cancelled`')
    expect(body).toContain('timeout-minutes')
    expect(body).toContain('did not succeed')
  })

  it('reports a failure as a failure', () => {
    expect(issueBody({ ...run, conclusion: 'failure' })).toContain('The job failed.')
  })

  it('carries the run link and attempt, which is the whole diagnostic', () => {
    const body = issueBody({ ...run, runAttempt: 2 })

    expect(body).toContain('https://github.com/o/r/actions/runs/1')
    expect(body).toContain('attempt 2')
  })

  it('names the jobs that did not succeed', () => {
    expect(issueBody({ ...run, failedJobs: ['Mutation Testing', 'Dependency Scan'] })).toContain(
      'Mutation Testing, Dependency Scan',
    )
  })

  it('reads as a report when there is no job to name', () => {
    const body = issueBody({ ...run, failedJobs: [] })

    expect(body).toContain('https://github.com/o/r/actions/runs/1')
    expect(body).not.toContain('Did not succeed:')
    expect(body).not.toContain('undefined')
  })

  it('says the job list could not be established rather than reading as an empty one', () => {
    // `null` is the caller saying the jobs read failed; `[]` is it having looked. Collapsing them would let a
    // broken lookup look like a run with nothing to name, which is a report that quietly says less than it
    // should — the failure this whole change exists to stop, one level down.
    const body = issueBody({ ...run, failedJobs: null })

    expect(body).toContain('could not be established')
    expect(body).toContain('https://github.com/o/r/actions/runs/1')
    expect(body).not.toContain('undefined')
  })

  it('points at the log instead of naming a cause it cannot know', () => {
    // A missing token scope and a bug in the caller both arrive here as `null`. An earlier version said "the
    // jobs API read failed", which was true of the first and false of the second — and cost a runner proof to
    // find out which, because the report sounded certain.
    const body = issueBody({ ...run, failedJobs: null })

    expect(body).toContain("see the reporting job's log")
    expect(body).not.toMatch(/API read failed/)
  })
})

describe('repeatComment', () => {
  it('says the run is still failing rather than restating the issue', () => {
    const comment = repeatComment({ ...run, conclusion: 'failure' })

    expect(comment).toContain('Still failing')
    expect(comment).toContain('https://github.com/o/r/actions/runs/1')
    expect(comment).toContain('`failure`')
  })
})
