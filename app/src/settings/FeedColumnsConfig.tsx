import { useTranslation } from 'react-i18next'
import { Button, Checkbox } from '../shared/ui/index.js'

/** One selectable column: its stable id and its already-resolved display label. */
export interface ColumnOption {
  id: string
  label: string
}

/**
 * Per-domain feed-column configurator: pick which columns show and in what order. Namespace-agnostic — the
 * caller passes column labels already resolved (from the `feed` namespace) and the chrome text from `settings`
 * — so it can serve both the Simulator and Receiver feeds unchanged.
 *
 * The order of `options` is the display order; unchecked options are hidden. The last visible column can't be
 * unchecked (a feed is never column-less). Reorder is via up/down buttons — no drag-and-drop dependency.
 */
export function FeedColumnsConfig({
  options,
  value,
  defaults,
  onChange,
  onCopyFromOther,
  copyFromOtherLabel,
}: {
  options: ColumnOption[]
  /** Ordered visible column ids. */
  value: string[]
  /** The default ordered ids, for the Reset action. */
  defaults: string[]
  onChange: (ids: string[]) => void
  onCopyFromOther: () => void
  copyFromOtherLabel: string
}) {
  const { t } = useTranslation('settings')

  // The visible ids kept to columns that still exist, then every remaining column appended (unchecked), so the
  // list shows all options with the visible ones first in their chosen order.
  const known = new Set(options.map((o) => o.id))
  const visible = value.filter((id) => known.has(id))
  const hidden = options.filter((o) => !visible.includes(o.id)).map((o) => o.id)
  const ordered = [...visible, ...hidden]
  const labelOf = (id: string) => options.find((o) => o.id === id)?.label ?? id

  const isVisible = (id: string) => visible.includes(id)
  const isLastVisible = (id: string) => visible.length === 1 && visible[0] === id

  const toggle = (id: string) => {
    onChange(isVisible(id) ? visible.filter((x) => x !== id) : [...visible, id])
  }

  // Move a visible column one step within the visible list; hidden columns don't participate in ordering.
  const move = (id: string, delta: -1 | 1) => {
    const i = visible.indexOf(id)
    const j = i + delta
    if (i < 0 || j < 0 || j >= visible.length) {
      return
    }
    const next = [...visible]
    ;[next[i], next[j]] = [next[j], next[i]]
    onChange(next)
  }

  return (
    <div className="space-y-2">
      <ul className="space-y-1">
        {ordered.map((id) => {
          const shown = isVisible(id)
          const pos = visible.indexOf(id)
          return (
            <li key={id} className="flex items-center gap-2">
              <Checkbox
                label={labelOf(id)}
                checked={shown}
                disabled={isLastVisible(id)}
                title={isLastVisible(id) ? t('feedColumns.minOne') : undefined}
                onChange={() => toggle(id)}
                className="flex-1"
              />
              <Button
                variant="secondary"
                size="sm"
                aria-label={t('feedColumns.moveUp', { column: labelOf(id) })}
                disabled={!shown || pos <= 0}
                onClick={() => move(id, -1)}
              >
                ▲
              </Button>
              <Button
                variant="secondary"
                size="sm"
                aria-label={t('feedColumns.moveDown', { column: labelOf(id) })}
                disabled={!shown || pos < 0 || pos >= visible.length - 1}
                onClick={() => move(id, 1)}
              >
                ▼
              </Button>
            </li>
          )
        })}
      </ul>
      <div className="flex gap-2 pt-1">
        <Button variant="secondary" size="sm" onClick={onCopyFromOther}>
          {copyFromOtherLabel}
        </Button>
        <Button variant="secondary" size="sm" onClick={() => onChange([...defaults])}>
          {t('feedColumns.reset')}
        </Button>
      </div>
    </div>
  )
}
