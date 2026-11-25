// Ambient types for the plain-ESM dev-script helper (mutation-floor.mjs), so its Vitest test type-checks without
// `allowJs`. Same arrangement as lib/rule-inventory.d.mts and lib/gate-inventory.d.mts, and it exists for the
// same reason: in-source suppressions are banned (see coding-guidelines.md, Bypasses), so the types are declared
// rather than silenced.
//
// The helper itself stays plain `.mjs`: it is imported by `scripts/check-mutation-floor.mjs`, which runs under
// node directly with no build step.

/** The mutation floors as enforced. Either is null when its source could not be read. */
export declare function readEnforcedFloors(input: {
    readonly strykerConfig: string
    readonly checkScript: string
}): {
    /** Stryker's `break` threshold, which the monthly whole-codebase run fails under. */
    readonly codebase: number | null
    /** The override `check.ps1` passes for a diff-scoped run. */
    readonly diff: number | null
    /** The uncompilable-mutant ceiling `check.ps1` holds for the whole-codebase run. */
    readonly ceiling: number | null
}

/** A document the drift check reads, named for the failure messages. */
export interface FloorDocument {
    readonly name: string
    readonly text: string
}

/** Drift between the enforced mutation floors and the documented ones, as human-readable failures. */
export declare function findFloorDrift(input: {
    readonly strykerConfig: string
    readonly checkScript: string
    readonly inventoryDoc: FloorDocument
    readonly narrativeDocs?: readonly FloorDocument[]
}): string[]
