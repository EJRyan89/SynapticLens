import { createContext, useContext } from 'react'

/** A page of the settings dialog: a node, and optionally one of its tabs. */
export interface SettingsLocation {
  node: string
  tab?: string
}

/**
 * What a panel deep inside a workspace may ask of the shell: open another workspace, or open Settings at a page.
 *
 * A context rather than props threaded down, because the panels that need it — the Sources panel's "Open a
 * Generator", a note offering to change the target it names — sit several components below the workspace, inside
 * shared components every workspace renders. Protocol-blind, like the rest of the shell: a type name and a settings
 * location, never what either is about.
 */
export interface ShellActions {
  openWorkspace: (type: string) => void
  openSettings: (at?: SettingsLocation) => void
}

export const ShellActionsContext = createContext<ShellActions | null>(null)

/**
 * The shell's actions, or null outside a shell — a component tested on its own. A consumer offers the action only
 * when there is one, so it renders exactly as before wherever nothing provides it.
 */
export const useShellActions = (): ShellActions | null => useContext(ShellActionsContext)
