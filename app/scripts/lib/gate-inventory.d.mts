// Ambient types for the plain-ESM dev-script helper (gate-inventory.mjs), so its Vitest test type-checks without
// `allowJs`. Same arrangement as lib/rule-inventory.d.mts, and it exists for the same reason: in-source
// suppressions are banned (see coding-guidelines.md, Bypasses), so the types are declared rather than silenced.
//
// The helper itself stays plain `.mjs`: it is imported by `scripts/check-gate-inventory.mjs`, which runs under
// node directly with no build step.

/** What check.ps1 declares about its own groups. */
export declare function readCheckScript(scriptText: string): {
    /** Every group, in the order the script validates them. */
    readonly groups: readonly string[]
    /** The groups a bare run executes. */
    readonly defaults: readonly string[]
    /** Groups where every check is advisory, so the group cannot fail a run. */
    readonly reporting: ReadonlySet<string>
}

/** A document the drift check reads, named for the failure messages. */
export interface GateDocument {
    readonly name: string
    readonly text: string
}

/** Drift between the checks check.ps1 runs and the checks the docs describe, as human-readable failures. */
export declare function findGateDrift(input: {
    readonly checkScript: string
    readonly inventoryDoc: GateDocument
    readonly routingDocs?: readonly GateDocument[]
    readonly narrativeDocs?: readonly GateDocument[]
}): string[]
