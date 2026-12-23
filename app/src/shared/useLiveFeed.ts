import {
  useCallback,
  useEffect,
  useEffectEvent,
  useMemo,
  useRef,
  useState,
  type ComponentProps,
} from 'react'
import { useTranslation } from 'react-i18next'
import type { components } from '../api/schema'
import { onConnected, trackSubscriptions } from '../api/signalr.js'
import { useSettings } from '../settings/settingsContext.js'
import { PATIENT_ID_DISPLAY } from '../settings/settingsPaths.js'
import type FeedPane from './FeedPane.jsx'
import { FEED_CAP, type Column } from './MessageFeed.jsx'
import { trimFeedBucket, DEFAULT_FEED_BUFFER, type FeedBufferPolicy } from './feedBuffer.js'
import {
  defaultVisibleColumnIds,
  resolveColumns,
  type FeedColumnDef,
  type FeedRenderContext,
} from './feedColumns.js'
import { useFeedFilter } from './feedFilter.js'
import { DEFAULT_PATIENT_ID_DISPLAY, type PatientIdDisplay } from './maskPatientId.js'
import { mergeFeedBuckets, mergeIntoBucket } from './mergeFeeds.js'
import { useFeedMessage } from './useFeedMessage.js'
import { reportError } from './reportError.js'
import { useFeedPolicyTrim } from './useFeedPolicyTrim.js'

type MessageDetail = components['schemas']['MessageDetail']

/** What every live feed row carries, whichever direction it travelled: its identity, its instant, its size. */
export interface LiveFeedRow {
  _key: string
  _t: number
  byteLength: number
}

/** The keys of `Row` whose value is a string — the only kind that can name a row's source. */
type StringKey<Row> = { [K in keyof Row]: Row[K] extends string ? K : never }[keyof Row]

interface LiveFeedOptions<Row extends LiveFeedRow> {
  workspaceId: string
  /** The source shown while not aggregating, or null when none is selected. */
  selectedId: string | null
  /**
   * The direction's hub event, delivered as finished rows for one source at a time. Read when the workspace
   * changes rather than on every render, so an inline function here is fine.
   */
  subscribe: (
    workspaceId: string,
    deliver: (sourceId: string, rows: Row[]) => void,
  ) => Promise<() => void>
  /**
   * Reads back what the workspace's instances already hold, delivered as finished rows the way `subscribe`
   * delivers a batch. The hub pushes each row once and does not replay it, so this is how a row pushed before the
   * connection came up — or while it was down — reaches the feed; it is read on mount and on every transition to
   * connected. Read when the workspace changes rather than on every render, so an inline function here is fine.
   */
  read: (workspaceId: string, deliver: (sourceId: string, rows: Row[]) => void) => Promise<void>
  /**
   * Reads a row's message. **Must be stable** — it keys the open handler, which the memoized feed receives as a
   * prop (`useFeedMessage`).
   */
  fetchMessage: (row: Row) => Promise<MessageDetail>
  /** The direction's column registry, and the settings paths its chosen columns and retention live at. */
  registry: FeedColumnDef<Row>[]
  columnsPath: string
  bufferPath: string
  /**
   * The row field naming the source a row came from. A key rather than a function, so it cannot be handed a new
   * identity on every render.
   */
  sourceKey: StringKey<Row>
  /**
   * Each source's label for the aggregate view's source column. **Memoize it** on the list it is built from: it
   * keys the merge, and that list gets a new identity on every refresh.
   */
  sourceLabels: ReadonlyMap<string, string>
  /** The aggregate source column's heading, already translated. */
  sourceColumnLabel: string
}

type FeedPaneProps<Row extends LiveFeedRow> = ComponentProps<typeof FeedPane<Row>>

/** The props of {@link FeedPane} that are not direction-specific, ready to spread. */
export type LiveFeedPane<Row extends LiveFeedRow> = Pick<
  FeedPaneProps<Row>,
  | 'hasSelection'
  | 'rows'
  | 'columns'
  | 'total'
  | 'selectedKey'
  | 'onRowClick'
  | 'aggregate'
  | 'onAggregateChange'
  | 'filterQuery'
  | 'onFilterQueryChange'
  | 'filtered'
  | 'viewing'
  | 'openError'
  | 'onCloseViewer'
>

// Stable empty reference so the memoized feed doesn't re-render for an unselected or empty source.
const NO_ROWS: never[] = []

/**
 * The live feed a stream view shows: per-source buffers fed by a hub event, retained by a policy, narrowed by a
 * filter, merged when aggregating, and the row that is open.
 *
 * Shared because none of it is direction-specific, which is the parity rule's test. What *is* per direction stays
 * at the call site — which event feeds it and how a batch becomes rows, where a message is read from, what a
 * source is called, and anything the detail pane says beyond the message itself — so the two views remain
 * separate components that are free to diverge, as `CLAUDE.md` requires.
 *
 * **Everything returned in `pane` is referentially stable across a batch for an unrelated source**, and that is
 * the contract this hook exists to keep: `MessageFeed` is memoized, and one prop with a fresh identity per render
 * defeats it as completely as five would (`code-review.md`). `StreamViews.test.tsx`'s render counter is what
 * notices when it is broken.
 */
export function useLiveFeed<Row extends LiveFeedRow>({
  workspaceId,
  selectedId,
  subscribe,
  read,
  fetchMessage,
  registry,
  columnsPath,
  bufferPath,
  sourceKey,
  sourceLabels,
  sourceColumnLabel,
}: LiveFeedOptions<Row>): { pane: LiveFeedPane<Row>; openedRow: Row | null } {
  const { t } = useTranslation('feed')
  const { get } = useSettings()
  // Per-source buffers. Bucketing keeps each source's array reference stable, so a batch for one source doesn't
  // change the selected source's rows — the memoized MessageFeed then skips re-rendering, which is what made
  // swapping and streaming sluggish. Aggregating merges the buckets.
  const [feeds, setFeeds] = useState<Record<string, Row[]>>({})
  const [aggregate, setAggregate] = useState(false)

  const { viewing, openedRow, selectedKey, openError, open, close } = useFeedMessage(fetchMessage)

  // Retention policy for the per-source buffers. Read through a ref so the subscription effect below can stay
  // keyed on [workspaceId] — re-subscribing on every policy tweak would tear down the hub subscription. The ref
  // always holds the latest policy for the async handler.
  const bufferPolicy = get(bufferPath, DEFAULT_FEED_BUFFER) as FeedBufferPolicy
  const policyRef = useRef(bufferPolicy)
  // Declared before the re-trim effect so the ref is current when that reads it.
  useEffect(() => {
    policyRef.current = bufferPolicy
  }, [bufferPolicy])

  // Both ways a row arrives go through here: a live batch, and a read-back after a connection that was not up.
  // The two overlap — the backend records a row before it pushes it — so a row is merged in by its key rather than
  // appended, and a read-back that finds nothing new leaves the bucket, and so the memoized feed, untouched.
  const deliver = useCallback((sourceId: string, rows: Row[]) => {
    setFeeds((prev) => {
      const bucket = prev[sourceId] ?? NO_ROWS
      const merged = mergeIntoBucket(bucket, rows)
      if (merged === bucket) return prev
      return { ...prev, [sourceId]: trimFeedBucket(merged, policyRef.current, Date.now()) }
    })
  }, [])

  // Effect events, so the subscription and the read-back follow the workspace and not the identity of the
  // caller's functions.
  const subscribeTo = useEffectEvent(() => subscribe(workspaceId, deliver))
  const readBack = useEffectEvent((into: typeof deliver) => read(workspaceId, into))
  useEffect(() => trackSubscriptions([subscribeTo()]), [workspaceId])

  // **On mount and on every transition to connected, the first included.** The hub does not replay, so whatever an
  // instance produced before this view's connection came up, or while it was down, exists for this feed only in
  // what the backend holds. Mount covers a view opened after the connection is already up, which sees no
  // transition at all. A read that fails leaves the feed as it was — what is shown is still true, only short — and
  // the next connect reads again. A read still in flight when the workspace changes or the view unmounts delivers
  // nothing, so one workspace's answer cannot land in another's feed.
  useEffect(() => {
    let current = true
    const into = (sourceId: string, rows: Row[]) => {
      if (current) deliver(sourceId, rows)
    }
    const reRead = () =>
      void readBack(into).catch((err: unknown) =>
        reportError('reading back a live feed failed', err),
      )
    reRead()
    const off = onConnected(reRead)
    return () => {
      current = false
      off()
    }
  }, [workspaceId, deliver])

  useFeedPolicyTrim(bufferPolicy, policyRef, setFeeds)

  // Stable, because it is a prop of the memoized feed: an inline arrow here would hand `MessageFeed` a new
  // handler on every batch and defeat the memo, whatever the rows did.
  const handleRowClick = useCallback(
    (row: Row) => {
      void open(row)
    },
    [open],
  )

  // Read here rather than inside the memo so it is an honest dependency: changing the policy must re-render
  // rows already on screen, which is the whole reason the value is not baked in when a batch arrives.
  const patientIdDisplay = get(PATIENT_ID_DISPLAY, DEFAULT_PATIENT_ID_DISPLAY) as PatientIdDisplay
  const renderContext: FeedRenderContext = useMemo(() => ({ patientIdDisplay }), [patientIdDisplay])

  // The user's chosen visible columns, in their chosen order (defaults = the default-visible columns). Keyed on
  // the joined ids (a string) rather than the array reference so the memo is stable between unrelated settings
  // changes, and re-derived from that key inside the memo so the dependency is honest for exhaustive-deps.
  const columnKey = (get(columnsPath, defaultVisibleColumnIds(registry)) as string[]).join(',')
  // The resolved definitions, memoized in their own right: the feed renders from them and the filter searches
  // them, and a fresh array on every render would give the filter's `apply` a new identity each time — which
  // is the memoization trap this feed is built to avoid.
  const resolvedDefs = useMemo(
    () => resolveColumns(registry, columnKey ? columnKey.split(',') : []),
    [registry, columnKey],
  )
  // Searching only the *visible* columns, so hiding a column takes its content out of the search.
  const { query, setQuery, active, apply } = useFeedFilter(resolvedDefs, t, renderContext)

  const columns: Column<Row>[] = useMemo(() => {
    const base = resolvedDefs.map((def) => ({
      key: def.id,
      label: t(def.labelKey),
      // Most columns are text alone; `render` is the exception that decorates it (see FeedColumnDef).
      render: (r: Row) => (def.render ?? def.value)(r, t, renderContext),
    }))
    // The aggregate source column is a mode indicator, not a user-chosen column, so it is prepended here
    // regardless of the configured set rather than living in the registry.
    return aggregate ? [{ key: '_source', label: sourceColumnLabel }, ...base] : base
  }, [t, aggregate, resolvedDefs, renderContext, sourceColumnLabel])

  // Single view returns the bucket *by reference* when nothing is being filtered, so an unrelated source's batch
  // still leaves the memoized feed untouched. `sourceLabels` is in the deps because the aggregate branch labels
  // rows with it — it gets a fresh identity on every list refresh, but that only re-runs a memo that returns the
  // same reference in single view, so the memoization the bucketing exists for is preserved.
  //
  // **The filter is applied per bucket, before the merge, and that ordering is the point.**
  // `mergeFeedBuckets` slices each bucket to `cap` *before* sorting, so filtering the merged result would only
  // ever search the newest `FEED_CAP` rows across every source — with three busy streams, a search would
  // silently miss thousands of retained messages that the retention policy says are still held.
  const shown = useMemo(() => {
    if (!aggregate) {
      return selectedId ? apply(feeds[selectedId] ?? NO_ROWS) : NO_ROWS
    }
    return mergeFeedBuckets(
      Object.values(feeds).map((bucket) => apply(bucket)),
      FEED_CAP,
    ).map((r) => {
      const sourceId = r[sourceKey] as string
      // A source removed since its rows arrived keeps its rows; the id is the honest fallback label.
      return { ...r, _source: sourceLabels.get(sourceId) ?? sourceId }
    })
  }, [feeds, aggregate, selectedId, sourceKey, sourceLabels, apply])

  // The merge is bounded and a filter narrows further, so the rendered length is not the number held — report
  // the real total whenever it can differ. Left undefined in the one case where it cannot, so an unfiltered
  // single-source feed keeps counting its own rows exactly as before.
  const total = aggregate
    ? Object.values(feeds).reduce((n, bucket) => n + bucket.length, 0)
    : active
      ? ((selectedId ? feeds[selectedId]?.length : 0) ?? 0)
      : undefined

  return {
    pane: {
      hasSelection: Boolean(selectedId),
      rows: shown,
      columns,
      total,
      selectedKey,
      onRowClick: handleRowClick,
      aggregate,
      onAggregateChange: setAggregate,
      filterQuery: query,
      onFilterQueryChange: setQuery,
      filtered: active,
      viewing,
      openError,
      onCloseViewer: close,
    },
    openedRow,
  }
}
