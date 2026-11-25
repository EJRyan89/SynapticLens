// Ambient types for the plain-ESM dev-script helper (worktree-fleet.mjs), so its Vitest test type-checks without
// `allowJs`. Same arrangement as rule-inventory.d.mts, and it exists so the test needs no local suppression —
// in-source suppressions are banned (see coding-guidelines.md, Bypasses), so the types are declared instead.
//
// The helper itself stays plain `.mjs`: it is imported by `scripts/fleet.mjs`, which runs under node directly
// with no build step.

/** One worktree as git reports it; `branch` is null when the worktree is detached. */
export interface Worktree {
    readonly path: string
    readonly branch: string | null
}

/** What the hub sees for one worktree: where it is, how far it has diverged, and what to do about it. */
export interface FleetRow extends Worktree {
    readonly isHub: boolean
    readonly dirty: number
    readonly ahead: number
    readonly behind: number
    readonly needsRebase: boolean
    readonly state: 'hub' | 'in progress' | 'ready to merge' | 'no commits'
}

/** Every worktree named by `git worktree list --porcelain`, in git's order (the main checkout first). */
export declare function parseWorktrees(porcelain: string): Worktree[]

/** The `:(exclude)` pathspecs that keep every worktree nested inside `tree` out of its `git status`. */
export declare function nestedTreeExcludes(
    tree: Worktree,
    worktrees: readonly Worktree[],
    platform?: NodeJS.Platform,
): string[]

/** Joins the worktree list to per-tree `git status --porcelain` and `git rev-list --left-right --count` output. */
export declare function buildFleetRows(input: {
    readonly worktrees: readonly Worktree[]
    readonly statusByPath: Readonly<Record<string, string>>
    readonly divergenceByPath: Readonly<Record<string, string>>
}): FleetRow[]
