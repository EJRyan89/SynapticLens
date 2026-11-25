import { useMemo, type ReactNode } from 'react'
import { Group, Panel, Separator, useDefaultLayout } from 'react-resizable-panels'
import { createSplitStorage } from './feedSplitStorage.js'

/** The layout id under which the shared feed/detail split ratio is remembered. */
const SPLIT_ID = 'feed-detail'

/**
 * Vertical split shared by the Simulator and Receiver views: a live message feed on top and, when a message
 * is open, a detail pane below with a draggable divider between them. With no detail open the feed takes the
 * full height (no handle). Sizes are percentages.
 *
 * When `persist` is on, the dragged ratio is remembered (across detail-opens and launches) via the library's
 * `useDefaultLayout`, gated by a storage adapter so `persist` off is exactly the pre-persistence behavior — a
 * default 60/40 every time. All splits share one remembered ratio (a single "where I like my divider").
 */
export default function FeedDetailLayout({
  feed,
  detail,
  persist = false,
}: {
  feed: ReactNode
  detail: ReactNode | null
  persist?: boolean
}) {
  // Rebuild the storage adapter when `persist` flips; the library re-reads it for both restore and save (its
  // callbacks carry `storage` in their deps), so toggling takes effect without waiting for a remount.
  const storage = useMemo(() => createSplitStorage(() => persist), [persist])
  // Hook runs before the early return below, per the rules of hooks.
  const { defaultLayout, onLayoutChanged } = useDefaultLayout({
    id: SPLIT_ID,
    storage,
    panelIds: ['feed', 'detail'],
    onlySaveAfterUserInteractions: true,
  })

  if (!detail) return <div className="flex-1 min-h-0">{feed}</div>

  return (
    <Group
      orientation="vertical"
      className="flex-1 min-h-0"
      // Only hand the library a layout when persisting. Off, `useDefaultLayout` still returns a *computed*
      // (even-split) layout, which would override the Panels' own 60/40 `defaultSize` — so off must fall
      // through to those defaults to stay exactly the pre-persistence experience.
      defaultLayout={persist ? defaultLayout : undefined}
      onLayoutChanged={onLayoutChanged}
    >
      <Panel id="feed" defaultSize="60" minSize="20" className="min-h-0">
        {feed}
      </Panel>
      <Separator className="h-1.5 shrink-0 bg-edge hover:bg-accent transition-colors" />
      <Panel id="detail" defaultSize="40" minSize="15" className="min-h-0">
        {detail}
      </Panel>
    </Group>
  )
}
