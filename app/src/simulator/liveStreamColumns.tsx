import {
  ackCodeClass,
  defaultVisibleColumnIds,
  hl7IdentityColumns,
  hl7PatientColumn,
  hl7RoutingColumns,
  type FeedColumnDef,
  type Hl7IdentityRow,
  type Hl7PatientRow,
  type Hl7RoutingRow,
} from '../shared/feedColumns.js'
import type { components } from '../api/schema'

type ValidationResult = components['schemas']['ValidationResult']

/** One sent-message row as delivered in a `MessagesSent` batch item. */
export interface SentItem extends Hl7IdentityRow, Hl7RoutingRow, Hl7PatientRow {
  messageIndex: number
  loopNumber: number
  msgType: string
  byteLength: number
  sentAtUtc: string
  ack: string
  /**
   * What is wrong with the acknowledgement that came back — empty when it was clean, when the stream was
   * created with checking off, or when nothing came back at all.
   *
   * Typed off the OpenAPI contract even though `MessagesSent` is a SignalR payload rather than a REST
   * response: the element really is the same `ValidationResult` the REST endpoints return, so borrowing the
   * generated type keeps the two from drifting apart by hand.
   */
  ackFindings: ValidationResult[]
}

/** A sent item enriched with its stream, a stable feed key, a parsed instant, and (aggregate) a source label. */
export type SentRow = SentItem & {
  streamId: string
  _key: string
  _t: number
  _source?: string
}

/**
 * The columns the Simulator feed can show, in default order. The single source of truth for both rendering
 * (the view maps these to `MessageFeed` columns) and configuration (the settings UI lists them by id + label).
 * The aggregate source column is not here — it is prepended by the view only in aggregate mode.
 */
export const SENT_COLUMNS: FeedColumnDef<SentRow>[] = [
  {
    id: 'time',
    labelKey: 'columns.sent',
    value: (r) => new Date(r.sentAtUtc).toLocaleTimeString(),
  },
  ...hl7RoutingColumns<SentRow>(),
  ...hl7IdentityColumns<SentRow>(),
  hl7PatientColumn<SentRow>(),
  { id: 'type', labelKey: 'columns.type', value: (r) => r.msgType },
  { id: 'bytes', labelKey: 'columns.bytes', value: (r) => String(r.byteLength) },
  {
    id: 'ack',
    labelKey: 'columns.ack',
    // One column, not two. An acknowledgement that arrives and says AA while being malformed or answering
    // somebody else's message is exactly the case an operator would otherwise scroll past, so the finding
    // overrides the code's own colour rather than sitting in a column beside it. The count is the affordance:
    // it says "open this row", and the detail pane says what is wrong.
    // Namespaced explicitly: the registry is handed a `t` bound to the feed namespace by whichever view is
    // rendering it, and nothing in this file says so — neither a reader nor `i18n:check` could tell.
    //
    // One of only two columns needing a `render` beside its `value`: the colour is the whole point, and the
    // text the two produce is deliberately identical so a filter and the feed cannot disagree about a row.
    value: (r, t) =>
      r.ackFindings.length > 0
        ? t('feed:ackSuspect', { code: r.ack, issues: r.ackFindings.length })
        : r.ack,
    render: (r, t) =>
      r.ackFindings.length > 0 ? (
        <span className="text-err">
          {t('feed:ackSuspect', { code: r.ack, issues: r.ackFindings.length })}
        </span>
      ) : (
        <span className={ackCodeClass(r.ack)}>{r.ack}</span>
      ),
  },
]

/** The default visible column ids, in default order. Seeds the `hl7.simulator.feedColumns` setting. */
export const DEFAULT_SENT_COLUMN_IDS: string[] = defaultVisibleColumnIds(SENT_COLUMNS)
