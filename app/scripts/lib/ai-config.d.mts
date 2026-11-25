// Ambient types for the plain-ESM Codex-adapter helper (ai-config.mjs), so its Vitest test type-checks without
// `allowJs`. Same arrangement as gate-inventory.d.mts and changed-scope.d.mts, and it exists so the test needs
// no local suppression — in-source suppressions are banned (see coding-guidelines.md, Bypasses).

export interface SkillMetadata {
    readonly name: string
    readonly description: string
    readonly keys: readonly string[]
    readonly body: string
}

export interface ParsedSkill {
    readonly metadata: SkillMetadata | undefined
    readonly errors: readonly string[]
}

export interface AdapterRootEntry {
    readonly name: string
    readonly isDirectory: boolean
    readonly isSymbolicLink: boolean
}

export interface SkillPair {
    readonly canonicalText: string
    readonly adapterText: string
    readonly adapterChildren: readonly string[]
    readonly adapterFileIsSymbolicLink: boolean
}

export interface AiConfigInput {
    readonly configText: string | null | undefined
    /** UTF-8 bytes in the canonical repository guidance. */
    readonly canonicalGuidanceBytes: number
    /** Root AGENTS files that would take precedence over the configured fallback. */
    readonly rootInstructionFiles: readonly string[]
    readonly canonicalNames: readonly string[]
    readonly adapterRootEntries: readonly AdapterRootEntry[]
    readonly skills: Readonly<Record<string, SkillPair>>
    /** The root CLAUDE.md, read for the directory-guidance table it must carry. */
    readonly rootGuidanceText?: string
    /** Repo-relative paths of every CLAUDE.md below the root, forward slashes. */
    readonly nestedGuidanceFiles?: readonly string[]
    /** `.claude/settings.json`, or null when absent. */
    readonly claudeSettingsText: string | null
    /** `.github/workflows/copilot-setup-steps.yml`, or null when absent. */
    readonly copilotSetupText: string | null
    /** Every tracked file, repo-relative with forward slashes, as `git ls-files` lists them. */
    readonly trackedFiles?: readonly string[]
}

/** The only body an adapter may carry, for the skill named `name`. */
export declare function expectedAdapterBody(name: string): string

/** Reads name, description, frontmatter keys and body out of a SKILL.md. */
export declare function parseSkillFrontmatter(content: string): ParsedSkill

/** True when the Codex config names CLAUDE.md as the project instruction fallback. */
export declare function configNamesClaudeFallback(configText: string): boolean

/** Every disagreement between the canonical Claude skills and their Codex adapters, as `path: message`. */
export declare function findAiConfigDrift(input: AiConfigInput): string[]
