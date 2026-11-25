// Ambient types for the plain-ESM dev-script helper (dev-port.mjs), so its Vitest test type-checks without
// `allowJs`. Same arrangement as worktree-fleet.d.mts and rule-inventory.d.mts, and it exists so the test needs
// no local suppression — in-source suppressions are banned (see coding-guidelines.md, Bypasses).

/** Where the port came from. `assigned` means the OS picked it, which is the default. */
export type DevPortSource = 'argument' | 'environment' | 'assigned'

export interface DevPort {
    readonly port: number
    readonly source: DevPortSource
}

export interface DevPortInput {
    readonly argv?: readonly string[]
    readonly env?: Readonly<Record<string, string | undefined>>
}

/** The explicitly requested port, or null when the caller expressed no preference. Throws on an invalid one. */
export declare function requestedPort(input?: DevPortInput): DevPort | null

/** A port the OS reports as free, obtained by binding port 0 on `host` and reading the assignment back. */
export declare function freePort(host?: string): Promise<number>

/** `requestedPort` if there is one, otherwise a freshly assigned port. */
export declare function resolveDevPort(
    input?: DevPortInput & { readonly host?: string },
): Promise<DevPort>
