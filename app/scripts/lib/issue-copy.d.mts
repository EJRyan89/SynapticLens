// Ambient types for the plain-ESM dev-script helper (issue-copy.mjs), so its Vitest test type-checks without
// `allowJs` — the same arrangement as issue-refs.d.mts. The helper stays plain `.mjs` because
// `scripts/copy-open-issues.mjs` runs it under node directly, with no build step.

/** One comment on an issue in the source repository. */
export interface SourceComment {
    /** The login that wrote it, or null for a deleted account. */
    author: string | null
    /** ISO 8601 timestamp. */
    createdAt: string
    body: string
}

/** One open item of the source repository, as the script reads it. */
export interface SourceIssue {
    number: number
    title: string
    body: string
    /** Label names. */
    labels: string[]
    /** The login that opened it, or null for a deleted account. */
    author: string | null
    /** ISO 8601 timestamp. */
    createdAt: string
    /** The issues endpoint returns pull requests too; those are never copied. */
    isPullRequest: boolean
    comments: SourceComment[]
}

/** A pointer that would name nothing, or something else, in the new repository. */
export interface Pointer {
    kind: 'not-copied' | 'decision-record' | 'commit' | 'branch' | 'link'
    text: string
}

/** A hand-written replacement for one pointer, applied to an issue's title, body and comments. */
export interface Override {
    find: string
    replace: string
}

/** The issues to copy, overrides applied, and everything that stops the copy. */
export interface PreparedCopy {
    issues: SourceIssue[]
    problems: string[]
}

/** How far a copy has got, keyed by the source issue's number. */
export interface CopyState {
    issues: Record<string, { number: number; bodySet: boolean; commentsPosted: number }>
}

/** The writes and the one read the copy makes against the target repository. */
export interface TargetRepository {
    listLabels(): Promise<string[]>
    createIssue(issue: { title: string; body: string; labels: string[] }): Promise<number>
    updateIssue(number: number, fields: { title: string; body: string }): Promise<void>
    createComment(number: number, body: string): Promise<void>
}

/** What a dry run shows for one issue. */
export interface IssuePreview {
    number: number
    title: string
    labels: string[]
    body: string
    comments: string[]
}

export declare function selectIssues(issues: readonly SourceIssue[]): SourceIssue[]

export declare function findPointers(
    text: string,
    context: { copied: ReadonlySet<number>; highestNumber: number; sourceRepo: string },
): Pointer[]

export declare function rewriteText(
    text: string,
    map: ReadonlyMap<number, number | string>,
    sourceRepo: string,
    targetRepo: string,
): string

export declare function renderIssue(
    issue: Pick<SourceIssue, 'author' | 'createdAt' | 'body'>,
): string

export declare function renderComment(comment: SourceComment): string

export declare function prepareCopy(options: {
    issues: readonly SourceIssue[]
    highestNumber: number
    sourceRepo: string
    overrides?: Readonly<Record<string, readonly Override[]>>
}): PreparedCopy

export declare function previewCopy(prepared: PreparedCopy, sourceRepo: string): IssuePreview[]

export declare function copyIssues(options: {
    prepared: PreparedCopy
    target: TargetRepository
    state: CopyState
    saveState: (state: CopyState) => void
    sourceRepo: string
    targetRepo: string
}): Promise<void>
