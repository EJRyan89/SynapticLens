// Ambient types for the plain-ESM dev-script helper (dependabot-groups.mjs), so its Vitest test type-checks
// without `allowJs`. Same arrangement as lib/gate-inventory.d.mts, and it exists for the same reason: in-source
// suppressions are banned (see coding-guidelines.md, Bypasses), so the types are declared rather than silenced.
//
// The helper itself stays plain `.mjs`: it is imported by `scripts/check-dependabot-groups.mjs`, which runs
// under node directly with no build step.

/** One entry under an ecosystem's `groups:` key. */
export interface DependabotGroup {
    readonly name: string
    /** The group's `patterns`, verbatim — wildcards and exact names alike. Empty when it declares none. */
    readonly patterns: readonly string[]
    /** The group's `dependency-type`, or undefined when it selects by pattern alone. */
    readonly dependencyType?: string
}

/** The npm dependency manifest, reduced to the two keys Dependabot's `dependency-type` distinguishes. */
export interface PackageManifest {
    readonly dependencies?: Readonly<Record<string, string>>
    readonly devDependencies?: Readonly<Record<string, string>>
}

/** A dependency named in the manifest, tagged with Dependabot's vocabulary rather than npm's. */
export interface DeclaredDependency {
    readonly name: string
    readonly type: 'production' | 'development'
}

/** The npm groups declared for one directory, in file order. */
export declare function readNpmGroups(
    configText: string,
    directory: string,
): {
    readonly groups: readonly DependabotGroup[]
    readonly errors: readonly string[]
}

/** Every dependency the manifest declares, production and development alike. */
export declare function readDependencies(packageJson: PackageManifest): DeclaredDependency[]

/** Where the config only appears to guarantee a group, as human-readable failures. */
export declare function findDependabotGroupDrift(input: {
    readonly configText: string
    readonly packageJson: PackageManifest
    /** The ecosystem entry to read; defaults to the one directory this repo configures. */
    readonly directory?: string
    /** Overrides the shipped pair list, so the rule can be exercised without restating it. */
    readonly lockstepPairs?: readonly (readonly [string, string])[]
}): string[]
