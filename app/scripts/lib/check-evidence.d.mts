// Ambient types for the plain-ESM failure-evidence helper (check-evidence.mjs), so its Vitest test
// type-checks without `allowJs`. Same arrangement as rejected-index.d.mts and gate-inventory.d.mts, and it
// exists so the test needs no local suppression — in-source suppressions are banned (see
// coding-guidelines.md, Bypasses).

/**
 * Every way `scripts/check.ps1` has stopped keeping the evidence a failed run produces, as messages naming
 * what was lost. Empty means intact.
 *
 * @param scriptText raw contents of `scripts/check.ps1`.
 */
export function findEvidenceDrift(scriptText: string): readonly string[]
