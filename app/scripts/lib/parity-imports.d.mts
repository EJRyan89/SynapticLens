// Ambient types for the plain-ESM dev-script helper (parity-imports.mjs), so its Vitest test type-checks
// without `allowJs`. Same arrangement as lib/gate-inventory.d.mts, and it exists for the same reason: in-source
// suppressions are banned (see coding-guidelines.md, Bypasses), so the types are declared rather than silenced.

/** The `.mjs` files a package.json command shells out to, in order. */
export declare function readNodeScripts(commandLine: string | undefined): string[]

/** Every module specifier a source file imports — static and dynamic alike. */
export declare function readImportSpecifiers(source: string): string[]

/** The package.json fields this check reads. */
export interface ScriptManifest {
    readonly scripts?: Readonly<Record<string, string>>
}

/** Imports the parity group's scripts could not resolve on a runner, as human-readable failures. */
export declare function findParityImportViolations(input: {
    readonly checkScript: string
    readonly packageJson: ScriptManifest
    /** Takes a path relative to `app/`, returns its source, or null when it is not there. */
    readonly readFile: (path: string) => string | null
}): string[]
