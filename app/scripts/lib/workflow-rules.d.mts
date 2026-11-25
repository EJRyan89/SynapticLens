// Ambient types for the plain-ESM dev-script helper (workflow-rules.mjs), so its Vitest test type-checks without
// `allowJs`. Same arrangement as lib/action-pins.d.mts, and for the same reason: in-source suppressions are
// banned (see coding-guidelines.md, Bypasses), so the types are declared rather than silenced.

/**
 * One step: the action it runs (empty for a `run:` step), its `run:` value — for a block scalar, the indicator and
 * then each script line — (empty for a `uses:` step), and its `with:` values as written.
 */
export interface WorkflowStep {
    readonly uses: string
    readonly run: string
    readonly with: Readonly<Record<string, string>>
}

export interface WorkflowJob {
    readonly needs: readonly string[]
    readonly hasTimeout: boolean
    /** The job's own scopes and their access as written, `*` holding a shorthand; empty when it declares none. */
    readonly permissions: Readonly<Record<string, string>>
    readonly steps: readonly WorkflowStep[]
}

export interface Workflow {
    readonly triggers: readonly string[]
    readonly hasPermissions: boolean
    /** Each workflow-level scope and its access as written; a shorthand such as `write-all` is under `*`. */
    readonly permissions: Readonly<Record<string, string>>
    readonly jobs: Readonly<Record<string, WorkflowJob>>
}

/** Reads a workflow in this repository's layout, throwing on content it cannot place. */
export declare function readWorkflow(text: string, file: string): Workflow

/**
 * One problem string per setup-node or setup-dotnet step that restores no dependency cache, or whose cache would
 * fail a job that can restore nothing.
 */
export declare function findUncachedToolchains(workflow: Workflow, file: string): string[]

/** One problem string per write access granted at workflow level rather than on the job that uses it. */
export declare function findWorkflowLevelWrites(workflow: Workflow, file: string): string[]

/**
 * One problem string per job holding `contents`, `id-token` or `attestations` write (or `write-all`) that also
 * checks out, provisions a toolchain or runs project code.
 */
export declare function findSigningJobsRunningProjectCode(
    workflow: Workflow,
    file: string,
): string[]
