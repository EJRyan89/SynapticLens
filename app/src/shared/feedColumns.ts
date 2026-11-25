import type { ReactNode } from 'react'
import type { TFunction } from 'i18next'
import { maskPatientId, type PatientIdDisplay } from './maskPatientId.js'
import { formatInstant } from './formatInstant.js'

/**
 * One available feed column: a stable id (used in the settings config and matching its `feed.json` label key),
 * the translation key for its header, and how to render a row's cell. The id is deliberately distinct from the
 * row's field name so it survives field renames and so `MessageFeed`'s `row[key]` fallback never applies —
 * `render` is always provided.
 */
/**
 * Display preferences a column may need at render time.
 *
 * A registry is a module-level constant, so it cannot read settings itself — but the two views that render
 * from it can, and they are the only callers of `render`. Passing the preferences down is what lets a policy
 * change re-render rows already on screen; masking at ingest instead would bake the choice into feed state.
 */
export interface FeedRenderContext {
  readonly patientIdDisplay: PatientIdDisplay
}

export interface FeedColumnDef<Row> {
  id: string
  labelKey: string
  /**
   * The cell as plain text — both what the feed shows by default and what a filter matches against.
   *
   * Text rather than a `ReactNode` because a filter cannot search a React element: `String(<span>AA</span>)`
   * is `[object Object]`, which is precisely the two acknowledgement columns, the ones most worth searching.
   * Making the text the *primary* fact and decoration the exception means a new column cannot be added
   * without saying how it filters — enforced by the type, and by the registry gate in `feedColumns.test.ts`.
   */
  value: (row: Row, t: TFunction, ctx: FeedRenderContext) => string
  /**
   * Optional decoration. Absent — the usual case — means the cell renders {@link value} as-is.
   *
   * A column supplying both is promising that the two agree: the rendered node must say what `value` says, or
   * the feed and its filter part company and a row disappears while still showing the text searched for.
   */
  render?: (row: Row, t: TFunction, ctx: FeedRenderContext) => ReactNode
  /**
   * Whether the column is shown to a user who has never configured their columns. Absent means yes.
   *
   * The registry stays the single source of truth — `FeedColumnsPanel` offers exactly what the feed can render,
   * so the two cannot drift — but "every column the feed has" and "every column worth showing by default" are
   * no longer the same list. A message's own MSH-7 timestamp is the first column to want this: useful when you
   * are comparing it against the wire time, noise beside it the rest of the time.
   *
   * This only ever affects users with no saved column config; a saved one is returned untouched.
   */
  defaultVisible?: boolean
}

/**
 * The HL7 identity fields every message carries, whichever direction it travelled.
 *
 * Both feed row types extend this, which is what lets the columns below be written once.
 */
export interface Hl7IdentityRow {
  /** MSH-10 — the sender's own id for this message, empty when it has no MSH. */
  controlId: string
  /** MSH-7 as an ISO instant, or null when the message carries no readable one. */
  messageTime: string | null
}

/**
 * The MSH-7 and MSH-10 columns, for either feed.
 *
 * Shared rather than written per registry: they read the same two fields and render them identically, so two
 * copies would be duplicated logic — which is exactly what the duplication gate caught when they were. The
 * Simulator ⇄ Receiver parity rule says anything not direction-specific belongs here, and neither of these is:
 * a control id means the same thing whichever way the message went.
 *
 * Ordering is left to the caller, because that *is* direction-specific.
 */
export function hl7IdentityColumns<Row extends Hl7IdentityRow>(): FeedColumnDef<Row>[] {
  return [
    {
      id: 'messageTime',
      labelKey: 'columns.messageTime',
      // Opt-in: beside the wire time this is exactly what timestamp-delta replay manipulates, but on its own it
      // is a second time column nobody asked for.
      defaultVisible: false,
      // Dated unless today: a replayed or imported message's MSH-7 can be years old, and a bare time reads as today.
      value: (r) => (r.messageTime === null ? '—' : formatInstant(r.messageTime)),
    },
    { id: 'controlId', labelKey: 'columns.controlId', value: (r) => r.controlId },
  ]
}

/**
 * The HL7 routing fields — who a message says it is from, and who it is addressed to.
 *
 * Kept apart from {@link Hl7IdentityRow} deliberately: MSH-10 and MSH-7 are *what and when*, MSH-3..6 are
 * *who*. They travel together and are configured together, but they answer different questions and one set is
 * shown by default while the other is not.
 */
export interface Hl7RoutingRow {
  /** MSH-3 and MSH-4, pipe-joined. Empty when the message has no MSH. */
  sender: string
  /** MSH-5 and MSH-6, pipe-joined. Empty when the message has no MSH. */
  receiver: string
}

/**
 * The sending and receiving app/facility columns, for either feed.
 *
 * Combined rather than four columns because that is the shape the Receiver's `sender` already had, and because
 * an application and its facility are read together — splitting them would double the width to say the same
 * thing. Both fields come from *message content*, not from the connection, so they vary per message and are
 * worth a column on the sent side as much as the received one.
 */
export function hl7RoutingColumns<Row extends Hl7RoutingRow>(): FeedColumnDef<Row>[] {
  return [
    { id: 'sender', labelKey: 'columns.sender', value: (r) => r.sender },
    {
      id: 'receiver',
      labelKey: 'columns.receiver',
      // Opt-in: "who sent this" is the question people actually ask of a feed, while "who was it addressed to"
      // matters when chasing a routing problem. Shown by default it would just widen every table.
      defaultVisible: false,
      value: (r) => r.receiver,
    },
  ]
}

/** The patient identifier a message carries, as both feeds report it. */
export interface Hl7PatientRow {
  /** PID-3 component 1 of its first repetition. Empty when the message has no PID. */
  patientId: string
}

/**
 * The patient-identifier column, for either feed.
 *
 * Opt-in, and deliberately the only column whose *rendering* is governed by a setting: it is the one field
 * here that identifies a person, so how much of it appears in a scrolling list is the operator’s call rather
 * than this codebase’s. See `maskPatientId` for what that policy does and does not cover.
 */
export function hl7PatientColumn<Row extends Hl7PatientRow>(): FeedColumnDef<Row> {
  return {
    id: 'patientId',
    labelKey: 'columns.patientId',
    defaultVisible: false,
    // Masked before the filter ever sees it, so a search matches what is on screen rather than the value
    // behind it. Masking is a display convenience and not a protection (see `maskPatientId`), so this is
    // consistency rather than a guarantee — but a box that finds rows whose visible text does not contain
    // the query would read as a bug either way.
    value: (r, _t, ctx) => maskPatientId(r.patientId, ctx.patientIdDisplay),
  }
}

/**
 * The colour of an acknowledgement code, in either feed: AA is good, no acknowledgement at all is neutral, and any
 * other code — AE, AR, or their commit-level equivalents — is a refusal.
 *
 * One rule for both directions, because the two ACK columns show the same vocabulary: the sent feed the code it
 * read back, the received feed the code it sent. Whole class names, never composed, so Tailwind's scanner sees
 * them.
 */
export function ackCodeClass(code: string): 'text-ok' | 'text-muted' | 'text-err' {
  if (code === 'AA') return 'text-ok'
  if (code === 'NoAck') return 'text-muted'
  return 'text-err'
}

/**
 * The ids a feed shows before the user configures anything — every column except those opting out.
 *
 * Seeds the `hl7.{simulator,receiver}.feedColumns` settings. Derived from the registry rather than hand-listed
 * so a new column cannot be forgotten here.
 */
export function defaultVisibleColumnIds<Row>(registry: FeedColumnDef<Row>[]): string[] {
  return registry.filter((c) => c.defaultVisible !== false).map((c) => c.id)
}

/**
 * Resolve an ordered list of visible column ids against a registry, dropping ids the registry no longer knows
 * (a column removed since the config was saved) and falling back to the defaults when nothing resolves, so a
 * feed is never left with no columns.
 *
 * The fallback is the **default-visible** set rather than the whole registry: a user whose saved config no
 * longer resolves should land where a fresh install does, not be handed columns that opt out of being shown by
 * default and which they never chose.
 */
export function resolveColumns<Row>(
  registry: FeedColumnDef<Row>[],
  visibleIds: string[],
): FeedColumnDef<Row>[] {
  const chosen = visibleIds
    .map((id) => registry.find((c) => c.id === id))
    .filter((c): c is FeedColumnDef<Row> => c !== undefined)
  return chosen.length > 0 ? chosen : registry.filter((c) => c.defaultVisible !== false)
}

/**
 * Copy a column config from one domain to another: keep the source's ordered visible ids that also exist in the
 * target registry. An empty result means the two share nothing, in which case the caller leaves the target
 * unchanged.
 *
 * **No column is exclusive to one side today** — the routing pair closed the last gap, where the Receiver had a
 * `sender` the Simulator lacked. The filter stays because the registries are free to diverge again (a patient
 * identifier would land differently on the two sides), and because it still drops an id a registry no longer
 * knows — a column removed since the config was saved.
 */
export function copyColumnsAcross(
  targetRegistry: { id: string }[],
  sourceVisibleIds: string[],
): string[] {
  const known = new Set(targetRegistry.map((c) => c.id))
  return sourceVisibleIds.filter((id) => known.has(id))
}
