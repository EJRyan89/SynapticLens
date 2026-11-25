import { useMemo, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import FeedDetailLayout from './FeedDetailLayout.jsx'
import MessageFeed, { type Column } from './MessageFeed.jsx'
import MessageViewer from './MessageViewer.jsx'
import { Alert, Checkbox, Input } from './ui/index.js'
import { useSettings } from '../settings/settingsContext.js'

/**
 * The feed-and-detail pane both live stream views render.
 *
 * `FeedDetailLayout` stays the generic splitter it always was; this is the layer above it — the specific
 * arrangement of "message feed on one side, viewer on the other, aggregate toggle in the header, prompt when
 * nothing is selected" that the Simulator and Receiver views had byte-identical copies of.
 *
 * `CLAUDE.md` keeps `LiveStreamView` and `ReceivedStreamView` as separate components so the sent and received
 * columns and behaviour *can* diverge, and that stays true: they still own their own feeds, subscriptions,
 * column registries and selection state. What is shared here is only the arrangement, which was not diverging.
 */
export default function FeedPane<Row extends { _key: string }>({
  hasSelection,
  rows,
  columns,
  total,
  selectedKey,
  onRowClick,
  aggregate,
  onAggregateChange,
  aggregateLabel,
  feedLabel,
  filterQuery,
  onFilterQueryChange,
  filtered,
  viewing,
  openError,
  onCloseViewer,
  detailExtra,
  emptyPrompt,
}: {
  hasSelection: boolean
  rows: Row[]
  columns: Column<Row>[]
  total: number | undefined
  selectedKey: string | null
  onRowClick: (row: Row) => void
  aggregate: boolean
  onAggregateChange: (next: boolean) => void
  aggregateLabel: string
  /** The feed grid's accessible name — which direction this feed shows. */
  feedLabel: string
  /**
   * The free-text narrowing box's contents. The *matching* is done by the caller, before it merges its
   * buckets — see `useFeedFilter`. This layer only owns where the control sits.
   */
  filterQuery: string
  onFilterQueryChange: (next: string) => void
  /** Whether `rows` is narrowed, so the feed reports matched-of-total instead of a plain count. */
  filtered: boolean
  viewing: Parameters<typeof MessageViewer>[0]['message'] | null
  /**
   * Why the row last clicked would not open, shown where its message would have been — so a click that failed is
   * never a click that did nothing. `useFeedMessage` composes it.
   */
  openError?: string | null
  onCloseViewer: () => void
  /**
   * Rendered under the viewer, for whatever the selected row has to say beyond the message itself — the
   * Simulator puts its acknowledgement findings here. A slot rather than a findings prop because the two
   * views are meant to be free to differ, and the layout has no business knowing what a finding is.
   */
  detailExtra?: ReactNode
  emptyPrompt: ReactNode
}) {
  // Read here rather than passed in: both views took these straight off the settings context and forwarded them
  // unchanged, so props would have been two more identical lines in each caller.
  const { get, fieldPathNotation, hl7StandardVersion } = useSettings()
  const { t } = useTranslation('feed')

  // Memoized because `MessageFeed` is `memo`-wrapped and this is one of its props: built inline it would get a
  // fresh identity on every batch (~100ms), so the feed would re-render even when its own rows had not changed
  // — the "memo without stable props" trap, which buys nothing. Declared above the early return so the hook
  // order is unconditional.
  const headerExtra = useMemo(
    () => (
      <>
        <Checkbox
          label={aggregateLabel}
          checked={aggregate}
          onChange={(e) => onAggregateChange(e.target.checked)}
        />
        {/*
          `type="search"` for the browser's own clear affordance — no new control, per the shared/ui
          vocabulary rule. The accessible name is translated, so tests select the stable test id
          instead of the label text.
        */}
        <Input
          type="search"
          data-testid="feed-filter"
          className="ml-auto w-48 py-0 text-xs"
          aria-label={t('filter.label')}
          placeholder={t('filter.placeholder')}
          value={filterQuery}
          onChange={(e) => onFilterQueryChange(e.target.value)}
        />
      </>
    ),
    [aggregate, aggregateLabel, onAggregateChange, filterQuery, onFilterQueryChange, t],
  )

  if (!hasSelection) {
    return (
      <div className="flex-1 flex items-center justify-center text-sm text-muted">
        {emptyPrompt}
      </div>
    )
  }

  return (
    <FeedDetailLayout
      persist={get('common.persistFeedSplit', false) as boolean}
      feed={
        <MessageFeed
          rows={rows}
          columns={columns}
          onRowClick={onRowClick}
          selectedKey={selectedKey}
          total={total}
          filtered={filtered}
          headerExtra={headerExtra}
          label={feedLabel}
        />
      }
      detail={
        viewing ? (
          <div className="flex flex-col h-full min-h-0">
            <div className="flex-1 min-h-0">
              <MessageViewer
                message={viewing}
                notation={fieldPathNotation}
                version={hl7StandardVersion}
                onClose={onCloseViewer}
              />
            </div>
            {detailExtra}
          </div>
        ) : openError ? (
          <Alert
            title={t('openFailed.title')}
            onDismiss={onCloseViewer}
            dismissLabel={t('openFailed.dismiss')}
          >
            {openError}
          </Alert>
        ) : null
      }
    />
  )
}
