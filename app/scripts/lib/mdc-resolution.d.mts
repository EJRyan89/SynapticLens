// Ambient types for the plain-ESM dev-script helper (mdc-resolution.mjs), so its Vitest test type-checks without
// `allowJs`. Same arrangement as lib/xlsx-cells.d.mts and lib/rule-inventory.d.mts, and for the same reason:
// in-source suppressions are banned (see coding-guidelines.md, Bypasses), so the types are declared instead.
//
// The helper itself stays plain `.mjs`: it is imported by `scripts/import-mdc-terms.mjs`, which runs under node
// directly with no build step.

/** Every code each reference id names, built from `[refId, code]` pairs. */
export declare function indexReferenceIds(
    pairs: Iterable<readonly [string, number]>,
): Map<string, Set<number>>

/** The one code a reference id names, or null when it names none or several. */
export declare function codeForReferenceId(
    index: Map<string, Set<number>>,
    refId: string,
): number | null

/** The body-site codes a `BodySiteCF_CODE10s` cell states, sorted, with the `0` placeholder dropped. */
export declare function bodySiteCodes(cell: string | undefined): number[]
