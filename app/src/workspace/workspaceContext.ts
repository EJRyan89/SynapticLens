import { createContext, useContext } from 'react'
import type { components } from '../api/schema'

/**
 * The active workspace tab: what the workspace endpoints return, plus what the client knows about how it opened.
 *
 * `initialSourceId` is **client-side only** and deliberately not part of the contract — the backend has no notion
 * of a workspace "starting with" a source, and inventing one would put UI intent into the API. It also does not
 * survive a restart: `session.json` stores `{type, displayName}`, and `ImportRegistry` is in-memory, so an id
 * restored from a previous run would name a source the backend no longer has. A tab claiming a source it cannot
 * load is worse than one with none.
 */
export type WorkspaceTab = components['schemas']['Workspace'] & WorkspaceProps

/**
 * What every workspace component may be handed. Only the two that consume a source read it; the rest ignore it,
 * which costs them nothing — a component declaring no props is assignable to one that accepts some.
 *
 * Here rather than in `WorkspaceHost.tsx` so the two workspaces can name it without importing from a component
 * module, which keeps Fast Refresh happy (a `.tsx` should export only components) and gives the prop one
 * definition instead of an inline copy per consumer.
 */
export interface WorkspaceProps {
  /** A source to start pointed at, when the tab was opened from a Landing recent item rather than from "+". */
  initialSourceId?: string
}

// Provides the active workspace's id + type so descendants scope API calls and event filtering.
export const WorkspaceContext = createContext<WorkspaceTab | null>(null)

export function useWorkspace(): WorkspaceTab {
  const ctx = useContext(WorkspaceContext)
  if (!ctx) throw new Error('useWorkspace must be used within a WorkspaceProvider')
  return ctx
}
