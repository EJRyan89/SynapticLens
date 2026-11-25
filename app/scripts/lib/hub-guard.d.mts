// Ambient types for the plain-ESM hub guard (hub-guard.mjs), so its Vitest suite type-checks without `allowJs`.
// Same arrangement as the other gate helpers beside it: in-source suppressions are banned (coding-guidelines.md,
// Bypasses), so the types are declared rather than silenced.

export declare function fromShellPath(value: string, platform?: NodeJS.Platform): string

/** One git call, and the directory it acts on — null when the command text does not settle it. */
export interface GitInvocation {
    readonly directory: string | null
    readonly subcommand: string
    readonly arguments: readonly string[]
}

export declare function gitInvocations(
    command: string,
    cwd: string,
    options?: { env?: Record<string, string | undefined>; platform?: NodeJS.Platform },
): { invocations: GitInvocation[]; notes: string[] }

/** The same result as `gitInvocations`, for a PowerShell command, read by PowerShell's own parser. */
export declare function powerShellInvocations(
    command: string,
    cwd: string,
    options?: { env?: Record<string, string | undefined>; platform?: NodeJS.Platform },
): { invocations: GitInvocation[]; notes: string[] }

export declare function writesCheckout(
    call: Pick<GitInvocation, 'subcommand' | 'arguments'>,
): boolean

/** The checkout holding a path, and the main worktree — the hub — it belongs to. */
export interface Checkout {
    readonly toplevel: string
    readonly hub: string
    readonly isHub: boolean
}

export interface Repository {
    checkoutOf(directory: string): Checkout | null
    guardEnabled(directory: string, notes: string[]): boolean
    isIgnored(target: string): boolean | null
}

export declare const gitRepository: Repository

export declare function decide(
    event: unknown,
    options?: {
        repository?: Repository
        env?: Record<string, string | undefined>
        platform?: NodeJS.Platform
    },
): { deny: string | null; notes: string[] }
