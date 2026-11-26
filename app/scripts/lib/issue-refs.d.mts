// Ambient types for the plain-ESM dev-script helper (issue-refs.mjs), so its Vitest test type-checks without
// `allowJs` — the same arrangement as comment-narration.d.mts. The helper stays plain `.mjs` because
// `scripts/check-issue-refs.mjs` runs it under node directly, with no build step.

import type { SourceFile } from './comment-narration.mjs'

/** Every citation of this repository's issues or pull requests, as `path:line: citation` failures. */
export declare function findIssueRefs(
    files: readonly SourceFile[],
    exemptions?: Readonly<Record<string, string>>,
): string[]
