// Ambient types for the plain-ESM rejected-alternatives helper (rejected-index.mjs), so its Vitest test
// type-checks without `allowJs`. Same arrangement as ai-config.d.mts and doc-metrics.d.mts, and it exists so
// the test needs no local suppression — in-source suppressions are banned (see coding-guidelines.md, Bypasses).

export interface RejectedRow {
    /** 1-based line in the index, so a failure names where to look. */
    readonly line: number
    readonly alternative: string
    /** Repo-relative path of the document that argues the rejection. */
    readonly source: string
    /** A phrase quoted from that document, which must still appear in it. */
    readonly anchor: string
}

export interface RejectedIndexInput {
    readonly indexText: string
    /** Repo-relative path to text, or null where the file could not be read. */
    readonly sources: Readonly<Record<string, string | null>>
}

export function parseRejectedIndex(text: string): readonly RejectedRow[]
export function findRejectedIndexDrift(input: RejectedIndexInput): readonly string[]
