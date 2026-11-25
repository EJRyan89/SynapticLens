// Ambient types for the plain-ESM documentation metrics helper (doc-metrics.mjs), so its Vitest test
// type-checks without `allowJs`. Same arrangement as ai-config.d.mts and changed-scope.d.mts, and it exists so
// the test needs no local suppression — in-source suppressions are banned (see coding-guidelines.md, Bypasses).

export interface DocumentMetrics {
    readonly path: string
    /** UTF-8 bytes, because that is the unit a byte limit is expressed in. */
    readonly bytes: number
    readonly lines: number
    /** Markdown table rows, excluding the `|---|` separator. */
    readonly tableRows: number
    readonly medianRow: number
    readonly p90Row: number
    readonly maxRow: number
    /** Phrasings that narrate the document's own past rather than stating what holds. */
    readonly historyMarkers: number
    readonly italicStar: number
    readonly italicUnderscore: number
}

export interface DocumentSet {
    readonly rows: readonly DocumentMetrics[]
    readonly total: {
        readonly bytes: number
        readonly lines: number
        readonly tableRows: number
        readonly historyMarkers: number
        readonly italicStar: number
        readonly italicUnderscore: number
    }
}

export function percentile(ascending: readonly number[], p: number): number
export function measureDocument(path: string, text: string): DocumentMetrics
export function measureAll(documents: readonly { path: string; text: string }[]): DocumentSet
