// Ambient types for the plain-ESM dev-script helper (xlsx-cells.mjs), so its Vitest test type-checks without
// `allowJs`. Same arrangement as electron/settingsStore.d.cts, and it exists so the test needs no local suppression. In-source suppressions are banned (see coding-guidelines.md, Bypasses), so the types are declared instead.

/**
 * Decoded cell values of one worksheet row, indexed by column so gaps are preserved.
 *
 * Sparse by design: a row that omits a cell leaves that index empty rather than shifting later columns left,
 * which is the defect this helper exists to prevent.
 */
export declare function cellsOf(rowXml: string): string[]
