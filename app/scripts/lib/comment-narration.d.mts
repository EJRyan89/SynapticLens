// Ambient types for the plain-ESM dev-script helper (comment-narration.mjs), so its Vitest test type-checks
// without `allowJs` — the same arrangement as rule-inventory.d.mts. The helper stays plain `.mjs` because
// `scripts/check-comment-narration.mjs` runs it under node directly, with no build step.

/** A file the check reads: a repo-relative POSIX path and its contents. */
export interface SourceFile {
    readonly name: string
    readonly text: string
}

/** The comment text on each line of a file that holds one, with one-based line numbers. */
export declare function commentLines(
    name: string,
    text: string,
): { readonly line: number; readonly text: string }[]

/** Every narrating phrase in the files' comments, as `path:line: "phrase"` failures. */
export declare function findNarration(
    files: readonly SourceFile[],
    exemptions?: Readonly<Record<string, string>>,
): string[]
