// Ambient types for the plain-ESM fuse policy (fusePolicy.mjs), so its Vitest test type-checks without `allowJs`.
// It stays plain `.mjs` because `scripts/verify-fuses.mjs` runs it under node directly, with no build step.

/** Whether each Electron fuse must be enabled in the packaged executable. */
export declare const FUSE_POLICY: Readonly<Record<string, boolean>>

/** Every way a fuse wire differs from the policy, as sentences; empty when it matches. */
export declare function fuseMismatches(
    wire: Record<string, unknown>,
    names: readonly string[],
): string[]
