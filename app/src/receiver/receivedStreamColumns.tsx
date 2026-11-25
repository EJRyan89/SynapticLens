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

/** One received-message row as delivered in a `MessagesReceived` batch item. */
export interface ReceivedItem extends Hl7IdentityRow, Hl7RoutingRow, Hl7PatientRow {
  index: number
  msgType: string
  byteLength: number
  receivedAtUtc: string
  /** The acknowledgement code this receiver sent — AA, AE or AR — or `NoAck` when the sender asked for none. */
  ack: string
}

/** A received item enriched with its receiver, a stable feed key, a parsed instant, and (aggregate) a source label. */
export type ReceivedRow = ReceivedItem & {
  receiverId: string
  _key: string
  _t: number
  _source?: string
}

/**
 * The columns the Receiver feed can show, in default order. The single source of truth for both rendering and
 * configuration. Every column here now has a Simulator counterpart — the routing pair closed the last gap.
 * The aggregate source column is prepended by the view only in aggregate mode, not here.
 */
export const RECEIVED_COLUMNS: FeedColumnDef<ReceivedRow>[] = [
  {
    id: 'time',
    labelKey: 'columns.received',
    value: (r) => new Date(r.receivedAtUtc).toLocaleTimeString(),
  },
  ...hl7RoutingColumns<ReceivedRow>(),
  ...hl7IdentityColumns<ReceivedRow>(),
  hl7PatientColumn<ReceivedRow>(),
  { id: 'type', labelKey: 'columns.type', value: (r) => r.msgType },
  { id: 'bytes', labelKey: 'columns.bytes', value: (r) => String(r.byteLength) },
  {
    id: 'ack',
    labelKey: 'columns.ack',
    // The code this receiver sent, which is its own verdict on the message — AE when validation found an error.
    // Named rather than reduced to "an ACK went back", so a refusal does not read like an acceptance.
    //
    // The Simulator's mirror of this is the other column carrying a `render`; both colour the code by
    // `ackCodeClass`, and both keep their `value` and their node saying the same words, so filtering and reading
    // agree.
    value: (r) => r.ack,
    render: (r) => <span className={ackCodeClass(r.ack)}>{r.ack}</span>,
  },
]

/** The default visible column ids, in default order. Seeds the `hl7.receiver.feedColumns` setting. */
export const DEFAULT_RECEIVED_COLUMN_IDS: string[] = defaultVisibleColumnIds(RECEIVED_COLUMNS)
