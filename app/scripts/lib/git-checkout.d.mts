// Ambient types for the plain-ESM checkout helper (git-checkout.mjs), so its Vitest test type-checks without
// `allowJs`. Same arrangement as the other gate helpers beside it.

/** The checkout holding a path, and the main worktree — the hub — it belongs to. */
export interface Checkout {
    readonly toplevel: string
    readonly hub: string
    readonly isHub: boolean
}

export declare function checkoutOf(directory: string, platform?: NodeJS.Platform): Checkout | null
