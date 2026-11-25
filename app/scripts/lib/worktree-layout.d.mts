// Ambient types for the plain-ESM worktree-layout helper (worktree-layout.mjs), so its Vitest test type-checks
// without `allowJs`. Same arrangement as the other gate helpers beside it.

export declare const WORKTREES_DIR: string

export declare function parseTask(
    argument: string | undefined,
):
    | { branch: string; folder: string; error?: undefined }
    | { error: string; branch?: undefined; folder?: undefined }

export declare function isOtherCheckout(directory: string): boolean

export declare function gitignoreIgnoresWorktrees(gitignoreText: string): boolean | null

export declare function findWorktreeLayoutProblems(input: {
    readonly worktreesIgnored: boolean
    readonly rootPackageJsonText: string
    readonly editorconfigText: string | null
}): string[]
