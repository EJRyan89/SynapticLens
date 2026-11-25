// Ambient types for the plain-ESM lock-scope helper (check-locks.mjs), so its Vitest test type-checks without
// `allowJs`. Same arrangement as check-evidence.d.mts and gate-inventory.d.mts, and it exists so the test
// needs no local suppression — in-source suppressions are banned (see coding-guidelines.md, Bypasses).

/**
 * Every way `scripts/check.ps1`'s two lock scopes have collapsed into one, as messages naming what stopped
 * being serialised. Empty means intact.
 *
 * @param scriptText raw contents of `scripts/check.ps1`.
 */
export function findLockDrift(scriptText: string): readonly string[]
