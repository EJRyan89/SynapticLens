// Ambient types for the plain-ESM dev-script helper (execution-times.mjs), so its Vitest test type-checks without
// `allowJs` — the same arrangement as comment-narration.d.mts. The helper stays plain `.mjs` because
// `scripts/check-execution-times.mjs` runs it under node directly, with no build step.

/** A file the check reads: a repo-relative POSIX path and its contents. */
export interface SourceFile {
    readonly name: string
    readonly text: string
}

/** Every recorded execution time in the files, as `path:line: "text" (shape)` failures. */
export declare function findExecutionTimes(files: readonly SourceFile[]): string[]
