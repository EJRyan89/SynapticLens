// Ambient types for the plain-ESM dev-script helper (i18n-keys.mjs), so its Vitest test type-checks without
// `allowJs`. Same arrangement as lib/dependabot-groups.d.mts and lib/gate-inventory.d.mts, and it exists for the
// same reason: in-source suppressions are banned (see coding-guidelines.md, Bypasses), so the types are declared
// rather than silenced.
//
// The helper itself stays plain `.mjs`: it is imported by `scripts/check-i18n.mjs`, which runs under node
// directly with no build step.

/** A key named in source, resolved to the namespace it belongs to. */
export interface QualifiedKey {
    readonly namespace: string
    readonly key: string
}

/** A `t()` or `label()` call whose key is built at runtime, and so cannot be resolved statically. */
export interface DynamicKeyUse {
    readonly namespace: string
    /** The template's raw text, interpolations included — e.g. `types.${wt.type}.name`. */
    readonly template: string
}

/** What one source file says about i18n keys. */
export interface KeyUse {
    /** The file's first `useTranslation('ns')`, or the fallback when it binds none. */
    readonly boundNamespace: string
    /** Expansions declared in `i18n-keys:` comments. */
    readonly annotated: readonly QualifiedKey[]
    /** Keys named outright, through `t('key')` or the smoke suite's `label(ns, key)`. */
    readonly named: readonly QualifiedKey[]
    readonly dynamic: readonly DynamicKeyUse[]
}

/** One scanned file. */
export interface SourceFile {
    /** Repo-relative, and used verbatim in messages so a failure names something openable. */
    readonly path: string
    readonly text: string
}

/** Every dotted key a catalogue object defines. */
export declare function flattenCatalogue(
    catalogue: object,
    prefix?: string,
    into?: Set<string>,
): Set<string>

/** The anchored pattern a dynamic key's template can produce, with each `${…}` widened to `.*`. */
export declare function shapeOf(template: string): RegExp

/** Reads one file's key use. `defaultNamespace` applies only where the file binds none. */
export declare function readKeyUse(
    text: string,
    options?: { readonly defaultNamespace?: string },
): KeyUse

/** Where the catalogue and the code disagree, in both directions, as human-readable failures. */
export declare function findI18nKeyDrift(input: {
    /** Namespace → parsed en catalogue. */
    readonly catalogues: Readonly<Record<string, object>>
    /** Every scanned file, renderer and smoke suite alike. */
    readonly sources: readonly SourceFile[]
}): {
    /** A key named in source that the catalogue does not define. */
    readonly missing: readonly string[]
    /** A dynamic key with no annotation matching its shape. */
    readonly undeclared: readonly string[]
    /** A catalogue key nothing in the tree reaches. */
    readonly unreached: readonly string[]
}
