// Ambient types for the plain-ESM dev-script helper (rule-inventory.mjs), so its Vitest test type-checks
// without `allowJs`. Same arrangement as electron/settingsStore.d.cts, and it exists so the test needs no local suppression. In-source suppressions are banned (see coding-guidelines.md, Bypasses), so the types are declared instead.
//
// The helper itself stays plain `.mjs`: it is imported by `scripts/check-rule-tags.mjs`, which runs under node
// directly with no build step.

/** Rule ids a document names: `explicit` as written, `all` with ranges expanded. */
export declare function readDocumentedRules(docText: string): {
    readonly explicit: Set<string>
    readonly all: Set<string>
}

/** A document the drift check reads, named for the failure messages. */
export interface RuleDocument {
    readonly name: string
    readonly text: string
}

/** Drift between the enforced rule set and the documented one, as human-readable failures. */
export declare function findRuleDrift(input: {
    readonly editorconfig: string
    readonly inventoryDoc: RuleDocument
    readonly narrativeDocs?: readonly RuleDocument[]
}): string[]
