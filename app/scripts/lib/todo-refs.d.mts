// Ambient types for the plain-ESM dev-script helper (todo-refs.mjs), so its Vitest test type-checks without
// `allowJs`. Same arrangement as lib/parity-imports.d.mts, and for the same reason: in-source suppressions are
// banned (see coding-guidelines.md, Bypasses), so the types are declared rather than silenced.

/** One `git grep` hit: a tracked file naming `TODO.md`, and the line it does it on. */
export interface TodoRefHit {
    readonly file: string
    readonly line: number | string
}

/** Tracked files allowed to name `TODO.md`, keyed by repo-relative path, valued by the reason. */
export declare const TODO_REF_EXEMPTIONS: Readonly<Record<string, string>>

/** Tracked references to `TODO.md` that break the rule, as human-readable failures. */
export declare function findTodoRefViolations(input: {
    readonly hits: readonly TodoRefHit[]
    readonly exemptions?: Readonly<Record<string, string>>
}): string[]
