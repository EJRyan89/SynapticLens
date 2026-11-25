// Ambient types for the plain-ESM mutation survivor selector (mutation-survivors.mjs), so its Vitest test
// type-checks without `allowJs`. Same arrangement as changed-scope.d.mts and dependabot-groups.d.mts, and it
// exists so the test needs no local suppression — in-source suppressions are banned (see coding-guidelines.md,
// Bypasses).

/** One surviving mutant, located repo-relatively. */
export interface Survivor {
    /** Repo-relative POSIX path, which is the only shape the GitHub review API accepts. */
    readonly path: string
    readonly line: number
    readonly mutatorName: string
    readonly replacement: string
}

/** A survivor GitHub will accept a review comment on, with the body to post. */
export interface SurvivorComment extends Survivor {
    readonly body: string
}

export interface SurvivorSelection {
    /** Survivors on a changed line, capped. */
    readonly inline: readonly SurvivorComment[]
    /** Everything else — off-diff lines, plus anything beyond the cap. Never dropped. */
    readonly summarised: readonly Survivor[]
    /** Every survivor in the report, so `inline + summarised` can be checked against it. */
    readonly total: number
}

export interface SelectSurvivorsInput {
    /** A parsed Stryker `mutation-report.json`. */
    readonly report: unknown
    /** Absolute path the report's file keys are rooted at. */
    readonly repoRoot: string
    /** Repo-relative POSIX path to the line numbers the diff touches. */
    readonly changedLines?: Readonly<Record<string, readonly number[]>>
    readonly cap?: number
}

/** Marks a comment as this tool's, so a re-run does not post it twice. */
export declare const SURVIVOR_MARKER: string

/**
 * The new-side line numbers a unified-diff patch covers — the set GitHub accepts a review comment on. Includes
 * context lines, not only added ones.
 */
export declare function changedLinesFromPatch(patch: string | undefined): number[]

/**
 * Split the report's survivors into those a review comment can be posted on and those that can only be listed.
 * Nothing is dropped: `inline.length + summarised.length === total`.
 */
export declare function selectSurvivors(input: SelectSurvivorsInput): SurvivorSelection
