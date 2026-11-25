// Ambient types for the plain-ESM CI scope helper (changed-scope.mjs), so its Vitest test type-checks without
// `allowJs`. Same arrangement as dev-port.d.mts and gate-inventory.d.mts, and it exists so the test needs no
// local suppression — in-source suppressions are banned (see coding-guidelines.md, Bypasses).

/**
 * True when every changed path is documentation and there is at least one, so CI may skip the checks that
 * documentation cannot break. Markdown another group already gates — anything under `app/`, and the generated
 * traceability matrix — is deliberately excluded, because a documentation-only run reaches only the `docs`
 * group. An empty list is deliberately false: an unreadable diff must run everything.
 */
export declare function isDocsOnly(paths: readonly string[]): boolean

/**
 * True when the diff is known to contain no C# at all, so the diff-scoped mutation job has nothing to do.
 * Wider than documentation-only: package, workflow and frontend-only changes qualify too. An empty or
 * unreadable diff is deliberately false, so the job runs — being wrong there costs a short run, not a defect.
 */
export declare function hasNoCSharp(paths: readonly string[]): boolean

/**
 * True when the diff reaches the mutation run's own toolchain — Stryker's pinned version, its
 * `stryker-config.json`, or `scripts/check.ps1` — so the mutation job runs a probe even though the diff holds no
 * C#. Read with `hasNoCSharp`: that says there is nothing to mutate, this says the run itself changed.
 */
export declare function touchesMutationToolchain(paths: readonly string[]): boolean
