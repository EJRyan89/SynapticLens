// Ambient types for the plain-ESM documentation-scope helper (docs-scope.mjs), so its Vitest test type-checks
// without `allowJs`. Same arrangement as lib/parity-imports.d.mts, and it exists for the same reason: in-source
// suppressions are banned (see coding-guidelines.md, Bypasses), so the types are declared rather than silenced.

/** One step of a workflow job, and whether a documentation-only change skips it. */
export interface WorkflowStep {
    readonly gated: boolean
    readonly run: string
}

/** One job of a workflow, and whether a documentation-only change skips the whole of it. */
export interface WorkflowJob {
    readonly name: string
    readonly gated: boolean
    readonly steps: readonly WorkflowStep[]
}

/** Every job in a workflow, with its condition and the commands its steps run. */
export declare function readWorkflowJobs(text: string): WorkflowJob[]

/** One workflow file, as read from `.github/workflows`. */
export interface WorkflowFile {
    readonly name: string
    readonly text: string
}

/** Everything that would make `ci.yml`'s documentation-only skip unsafe, as human-readable failures. */
export declare function findDocsScopeViolations(input: {
    readonly workflows: readonly WorkflowFile[]
    readonly checkScript: string
}): string[]
