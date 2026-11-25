// Ambient types for the plain-ESM dev-script helper (scheduled-failure.mjs), so its Vitest test type-checks
// without `allowJs`. Same arrangement as lib/dependabot-groups.d.mts, and it exists for the same reason:
// in-source suppressions are banned (see coding-guidelines.md, Bypasses), so the types are declared rather than
// silenced.
//
// The helper itself stays plain `.mjs`: it is imported by `scripts/report-scheduled-failure.mjs`, which runs
// under node directly with no build step.

/** The label every report carries, so a backlog view filtered by label leaves it out. */
export declare const TRACKING_LABEL: string

/**
 * One item from `GET /repos/{repo}/issues`, reduced to what the lookup reads. `pull_request` is present only on
 * a pull request, which is how that endpoint distinguishes the two.
 */
export interface IssueListItem {
    readonly number: number
    readonly title: string
    readonly pull_request?: unknown
}

/** The run being reported, as the workflow's own context supplies it. */
export interface ScheduledRun {
    /** The workflow's display name, which is what the tracking issue is keyed on. */
    readonly workflow: string
    /** The dependent job's `result`: `failure`, `cancelled` or `skipped`. */
    readonly conclusion: string
    readonly runUrl: string
    readonly runAttempt: number
    /**
     * The jobs that did not succeed, or `null` when the caller could not look — the two are rendered
     * differently, so a failed lookup never reads as a run with nothing to name.
     */
    readonly failedJobs: readonly string[] | null
}

/** The one issue title this reporter maintains for a workflow. Stable across runs, so it dedupes. */
export declare function issueTitle(workflowName: string): string

/** The open tracking issue with exactly this title, ignoring pull requests, or undefined when there is none. */
export declare function findTrackingIssue(
    issues: readonly IssueListItem[],
    title: string,
): IssueListItem | undefined

/** The body of the issue opened the first time a workflow's scheduled run stops succeeding. */
export declare function issueBody(run: ScheduledRun): string

/** What gets added to the tracking issue when it is already open. */
export declare function repeatComment(run: ScheduledRun): string
