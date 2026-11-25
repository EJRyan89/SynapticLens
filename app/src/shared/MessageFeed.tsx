import { memo, useEffect, useRef, useState, type KeyboardEvent, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { Checkbox } from './ui/index.js'

export interface Column<Row> {
  key: string
  label: string
  render?: (row: Row) => ReactNode
}

/**
 * DOM render-safety cap: the most rows the feed will lay out at once, and the bound the aggregate merge works
 * to. Retention (how many rows are *kept* in memory) is the per-feed buffer policy's job (`trimFeedBucket`);
 * this only limits `<tr>` nodes when a feed's buffer is set larger than the cap.
 */
export const FEED_CAP = 1000

interface MessageFeedProps<Row extends { _key?: string | number }> {
  rows: Row[]
  columns: Column<Row>[]
  onRowClick?: (row: Row) => void
  /** `_key` of the row currently open in the detail viewer, highlighted in the feed. */
  selectedKey?: string | number | null
  cap?: number
  /** Control rendered beside the count/auto-scroll header controls (e.g. the aggregate toggle). */
  headerExtra?: ReactNode
  /**
   * True number of buffered messages, when `rows` is a bounded slice of a larger buffer (the aggregate
   * view). Defaults to `rows.length`.
   */
  total?: number
  /**
   * Whether `rows` has been narrowed by an active filter — the header then reports matched-of-total, and an
   * empty feed says the search found nothing rather than showing a bare table.
   *
   * A flag rather than something derived from `rows.length !== total`, because those already differ without
   * any filter: the aggregate view renders a bounded slice of a larger buffer and deliberately reports the
   * true total. Narrowing happens upstream (before the chronological merge), so this is all the feed needs
   * to know about it.
   */
  filtered?: boolean
  /** The grid's accessible name — which feed this is ("Sent messages", "Received messages"). */
  label: string
}

/**
 * Which row holds the feed's one Tab stop: the row last moved to, while it is still shown; otherwise the open
 * row; otherwise the newest. Kept by key, so rows arriving or being trimmed do not move it to another message.
 */
function tabStopKey<Row extends { _key?: string | number }>(
  shown: Row[],
  focusedKey: string | number | null,
  selectedKey: string | number | null | undefined,
): string | number | undefined {
  const has = (key: string | number | null | undefined): key is string | number =>
    key != null && shown.some((r) => r._key === key)
  if (has(focusedKey)) return focusedKey
  if (has(selectedKey)) return selectedKey
  return shown.at(-1)?._key
}

/**
 * Virtualized-ish real-time feed shared by the Simulator (sent) and Receiver (received). Keeps a
 * capped ring buffer so memory stays bounded during long/looping runs. `columns` describes how to
 * render each row; `rows` is the current buffer (newest last). Memoized (see the wrapped export) so a
 * high-frequency live feed only re-renders the table when its own rows/columns actually change — callers
 * must pass referentially-stable `rows`/`columns`/`onRowClick` (per-stream buffers + useMemo/useCallback).
 */
function MessageFeed<Row extends { _key?: string | number }>({
  rows,
  columns,
  onRowClick,
  selectedKey,
  cap = FEED_CAP,
  headerExtra,
  total,
  filtered = false,
  label,
}: MessageFeedProps<Row>) {
  const { t } = useTranslation('feed')
  const [autoScroll, setAutoScroll] = useState(true)
  const [focusedKey, setFocusedKey] = useState<string | number | null>(null)
  const endRef = useRef<HTMLDivElement>(null)
  const bodyRef = useRef<HTMLTableSectionElement>(null)
  const shown = rows.length > cap ? rows.slice(rows.length - cap) : rows
  const stopKey = tabStopKey(shown, focusedKey, selectedKey)

  // Arrows, Home and End move focus between rows; Enter and Space open the focused one. Moving never opens:
  // opening fetches the message, and an arrow held down would fetch every row it passed.
  const onRowKeyDown = (
    event: KeyboardEvent<HTMLTableRowElement>,
    index: number,
    row: Row,
  ): void => {
    const target = { ArrowDown: index + 1, ArrowUp: index - 1, Home: 0, End: shown.length - 1 }[
      event.key
    ]
    if (target !== undefined) {
      event.preventDefault()
      const next = Math.min(Math.max(target, 0), shown.length - 1)
      setFocusedKey(shown[next]._key ?? null)
      ;(bodyRef.current?.rows[next] as HTMLElement | undefined)?.focus()
    } else if (event.key === 'Enter' || event.key === ' ') {
      event.preventDefault()
      onRowClick?.(row)
    }
  }

  useEffect(() => {
    if (autoScroll && endRef.current?.scrollIntoView)
      endRef.current.scrollIntoView({ block: 'end' })
  }, [shown.length, autoScroll])

  return (
    <div className="flex flex-col h-full min-h-0">
      <div className="flex items-center gap-3 px-2 py-1 text-xs text-muted border-b border-edge">
        <span>
          {filtered
            ? t('filter.matches', { shown: rows.length, total: total ?? rows.length })
            : t('messages', { count: total ?? rows.length })}
        </span>
        <Checkbox
          label={t('autoScroll')}
          checked={autoScroll}
          onChange={(e) => setAutoScroll(e.target.checked)}
        />
        {headerExtra}
      </div>
      <div className="flex-1 overflow-auto font-mono text-xs">
        {/* A grid rather than a plain table because its rows are things you open: one Tab stop on the rows, the
            arrows between them, Enter or Space to open — so the feed works without a mouse, and a keyboard user
            reaching a long feed can scroll it by moving through it (axe: scrollable-region-focusable). */}
        <table role="grid" aria-label={label} className="w-full">
          <thead className="sticky top-0 bg-surface">
            <tr className="text-muted text-left">
              {columns.map((c) => (
                <th key={c.key} className="px-2 py-1 font-normal">
                  {c.label}
                </th>
              ))}
            </tr>
          </thead>
          <tbody ref={bodyRef}>
            {shown.map((row, i) => {
              const selected = selectedKey != null && row._key === selectedKey
              return (
                <tr
                  key={row._key ?? i}
                  // Written out, not implicit: jsx-a11y reads a bare <tr> as non-interactive and refuses the
                  // tabIndex and key handler a grid row needs.
                  role="row"
                  tabIndex={row._key === stopKey ? 0 : -1}
                  onKeyDown={(e) => onRowKeyDown(e, i, row)}
                  onFocus={() => setFocusedKey(row._key ?? null)}
                  aria-selected={selected}
                  // The bar, not the background, is what says "this row". Holding every foreground a row
                  // carries to AA caps how far any background can sit from --bg and --surface-2 in luminance
                  // (1.10:1 light, 1.27:1 dark), which is below the point the two stop being tellable apart —
                  // so the surface carries legibility and hue, and `border-accent` carries the distinction,
                  // including in greyscale. Unselected rows reserve the same width so nothing shifts.
                  // The bar paints only because Tailwind's preflight sets `border-collapse: collapse` on
                  // tables — in the separated-borders model a `<tr>` border is not drawn at all — so
                  // `border-separate` here would remove it, and no test would notice: jsdom paints nothing.
                  className={`cursor-pointer border-l-2 ${
                    selected
                      ? 'bg-surface-selected border-accent'
                      : 'border-transparent hover:bg-surface2'
                  }`}
                  onClick={() => onRowClick?.(row)}
                >
                  {columns.map((c) => (
                    <td key={c.key} className="px-2 py-0.5 whitespace-nowrap">
                      {c.render ? c.render(row) : (row as Record<string, ReactNode>)[c.key]}
                    </td>
                  ))}
                </tr>
              )
            })}
          </tbody>
        </table>
        {/*
          Only for a search that found nothing. A feed that is empty because its stream has not sent anything
          yet is not a failed search, and must not grow a line saying it is.
        */}
        {filtered && shown.length === 0 && (
          <div className="px-2 py-3 text-center text-muted">{t('filter.noMatches')}</div>
        )}
        <div ref={endRef} />
      </div>
    </div>
  )
}

// Memoized so an unrelated parent re-render (e.g. another stream's live batch) doesn't re-render the whole
// table. `as typeof MessageFeed` preserves the generic `<Row>` signature that React.memo would otherwise erase.
export default memo(MessageFeed) as typeof MessageFeed
