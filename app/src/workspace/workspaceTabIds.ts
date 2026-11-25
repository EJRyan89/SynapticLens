/**
 * The DOM ids tying each workspace tab to the panel it controls.
 *
 * Both halves of the pair are generated from one place so `aria-controls` (on the tab, in `TabBar`) and
 * `aria-labelledby` (on the panel, in `WorkspaceHost`) cannot drift apart — a mismatch breaks the relationship
 * silently, since nothing renders differently when an `aria-*` reference points at nothing.
 *
 * A `.ts` module rather than living in `TabBar.tsx`: a `.tsx` file should export only components, or Fast
 * Refresh stops working for it.
 */
export const tabDomId = (workspaceId: string): string => `tab-${workspaceId}`
export const panelDomId = (workspaceId: string): string => `panel-${workspaceId}`
