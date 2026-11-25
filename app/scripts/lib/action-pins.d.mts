// Ambient types for the plain-ESM dev-script helper (action-pins.mjs), so its Vitest test type-checks without
// `allowJs`. Same arrangement as lib/parity-imports.d.mts, and for the same reason: in-source suppressions are
// banned (see coding-guidelines.md, Bypasses), so the types are declared rather than silenced.

/**
 * One problem string per `uses:` line that is neither a local action nor pinned to a 40-character commit SHA
 * followed by a `# vX.Y.Z` comment.
 */
export declare function findUnpinnedActions(text: string, file: string): string[]
