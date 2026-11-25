import type { components } from '../api/schema'

/**
 * A workspace kind the backend knows about, taken from the generated contract.
 *
 * Typed from `WorkspaceType` rather than `string` because `POST /api/workspaces` binds this to a C# enum, so a
 * type only the frontend believes in fails to bind and the tab silently never opens — no error on screen, and no
 * renderer test can see it, since those mock the API. That is precisely how `Generator` and `Validator` first
 * shipped here, caught only by the smoke suite driving the packaged app. `npm run typecheck` now catches it, one
 * regeneration of `schema.d.ts` earlier.
 */
type WorkspaceTypeName = components['schemas']['WorkspaceType']

export interface WorkspaceTypeInfo {
  type: WorkspaceTypeName
  icon: string
  chip: string
  hoverBorder: string
}

// Single source of truth for the workspace types — shared by the TabBar (badges + new-tab menu)
// and the Landing screen so they can never drift. `chip` is a fixed identity color that reads on both
// light and dark surfaces (white glyph on a medium hue); the app's accent/chrome is neutral graphite.
// Display name + description are user-facing prose and live in i18n (common.types.<type>), not here.
//
// The Analyzer type is intentionally absent: its UI was removed while the analysis design is worked out
// (the Hl7.Analyzer project and /api/analysis remain on the backend). Re-add an entry here to bring it back.
export const WORKSPACE_TYPES: WorkspaceTypeInfo[] = [
  { type: 'Simulator', icon: '▶', chip: 'bg-orange-600', hoverBorder: 'hover:border-orange-500' },
  { type: 'Receiver', icon: '⬇', chip: 'bg-emerald-700', hoverBorder: 'hover:border-emerald-600' },
  { type: 'Generator', icon: '✱', chip: 'bg-violet-700', hoverBorder: 'hover:border-violet-600' },
  { type: 'Validator', icon: '✓', chip: 'bg-sky-700', hoverBorder: 'hover:border-sky-600' },
]

export const TYPE_STYLE: Record<string, WorkspaceTypeInfo> = Object.fromEntries(
  WORKSPACE_TYPES.map((t) => [t.type, t]),
)

/**
 * Chip for a type this build does not ship — a session saved by an older version, say.
 *
 * Lives here rather than inline at the point of use because this file is the *named* exception to the
 * semantic-token rule: identity colours are deliberately fixed hues. The fallback was sitting in `TabBar.tsx`,
 * which put a raw palette class outside the exception and is exactly the drift the token rule now catches.
 */
export const UNKNOWN_TYPE_STYLE: Pick<WorkspaceTypeInfo, 'chip' | 'icon'> = {
  chip: 'bg-slate-500',
  icon: '•',
}
