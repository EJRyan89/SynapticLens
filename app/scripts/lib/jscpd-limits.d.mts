// Ambient types for the plain-ESM dev-script helper (jscpd-limits.mjs), so its Vitest test type-checks without
// `allowJs`. Same arrangement as lib/mutation-floor.d.mts, for the same reason: in-source suppressions are banned
// (see coding-guidelines.md, Bypasses), so the types are declared rather than silenced.

/** A `maxSize` value in bytes, or null when it is not a size jscpd would read. */
export declare function parseSize(value: unknown): number | null

/** The roots `npm run duplication` hands jscpd, or null when the script names none. */
export declare function readScanRoots(packageJsonText: string): string[] | null

/** What the guard reads from `.jscpd.json`. The other fields are only meaningful when `problems` is empty. */
export interface ScanConfig {
    readonly problems: string[]
    readonly extensions: readonly string[]
    readonly ignore: readonly string[]
    readonly maxLines: number
    readonly maxSize: number | null | undefined
}

export declare function readScanConfig(configText: string): ScanConfig

/** One file the scan reads, measured. */
export interface MeasuredFile {
    readonly path: string
    readonly lines: number
    readonly bytes: number
}

/** The files jscpd would skip under these limits, as human-readable failures. */
export declare function findFilesBeyondLimits(
    limits: { readonly maxLines: number; readonly maxSize: number },
    files: readonly MeasuredFile[],
): string[]
