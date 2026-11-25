// Ambient types for the plain-ESM dev-script helper (binary-files.mjs), so its Vitest test type-checks without
// `allowJs` — the same arrangement as issue-refs.d.mts. The helper stays plain `.mjs` because
// `scripts/check-binary-files.mjs` runs it under node directly, with no build step.

/** A tracked file's content, and whether `.gitattributes` declares it binary. */
export interface TrackedFile {
    readonly name: string
    readonly bytes: Uint8Array
    readonly declaredBinary: boolean
}

/** Every undeclared file holding a NUL byte, as `path: NUL byte at offset N` failures. */
export declare function findUndeclaredBinaries(files: readonly TrackedFile[]): string[]
