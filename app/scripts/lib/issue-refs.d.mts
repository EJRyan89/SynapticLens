// Ambient types for the plain-ESM dev-script helper (issue-refs.mjs), so its Vitest test type-checks without
// `allowJs` — the same arrangement as comment-narration.d.mts. The helper stays plain `.mjs` because
// `scripts/check-issue-refs.mjs` runs it under node directly, with no build step.

import type { SourceFile } from './comment-narration.mjs'

/** One bare `#N` citation found in a stretch of text. */
export interface BareCitation {
    /** Offset of the `#` in the text searched. */
    at: number
    /** The citation as written, `#` included. */
    text: string
    /** The number it cites. */
    number: number
}

/** Every bare `#N` in `text` that reads as a citation rather than a colour, an entity or another repository's item. */
export declare function bareCitations(text: string): BareCitation[]

/** Every citation of this repository's issues or pull requests, as `path:line: citation` failures. */
export declare function findIssueRefs(
    files: readonly SourceFile[],
    exemptions?: Readonly<Record<string, string>>,
): string[]
