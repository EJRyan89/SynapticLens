import { describe, it, expect } from 'vitest'
import type { TFunction } from 'i18next'
import type { ReactElement } from 'react'
import { resolveColumns, copyColumnsAcross, type FeedColumnDef } from '../shared/feedColumns.js'
import {
  SENT_COLUMNS,
  DEFAULT_SENT_COLUMN_IDS,
  type SentRow,
} from '../simulator/liveStreamColumns.js'
import {
  RECEIVED_COLUMNS,
  DEFAULT_RECEIVED_COLUMN_IDS,
  type ReceivedRow,
} from '../receiver/receivedStreamColumns.js'

// The HL7 fields every column reads, on a row of each direction. Shared by the value-type assertion below.
const identity = {
  controlId: 'MSG00001',
  messageTime: '2026-08-22T10:00:00.000Z',
  sender: 'EPIC|HOSP',
  receiver: 'LAB|HOSP',
  patientId: '12345',
  msgType: 'ADT^A01',
  byteLength: 120,
  _key: 'k',
  _t: 0,
}

const sentRow: SentRow = {
  ...identity,
  streamId: 's1',
  messageIndex: 0,
  loopNumber: 0,
  sentAtUtc: '2026-08-22T10:00:01.000Z',
  ack: 'AA',
  ackFindings: [],
}

const receivedRow: ReceivedRow = {
  ...identity,
  receiverId: 'r1',
  index: 0,
  receivedAtUtc: '2026-08-22T10:00:01.000Z',
  ack: 'AA',
}

describe('the message-time column', () => {
  // A replayed capture carries the MSH-7 it was captured with — the NIST IPEC sample's is in 2012 — and a time
  // alone read as today. Asserted in both directions because the column is shared, not written twice.
  const t = ((key: string) => key) as unknown as TFunction
  const ctx = { patientIdDisplay: 'full' } as const
  const messageTime = '2012-12-05T20:53:33Z'

  it('dates an MSH-7 that is not today in the sent feed', () => {
    const col = SENT_COLUMNS.find((c) => c.id === 'messageTime')!
    expect(col.value({ ...sentRow, messageTime }, t, ctx)).toMatch(/2012/)
  })

  it('dates an MSH-7 that is not today in the received feed', () => {
    const col = RECEIVED_COLUMNS.find((c) => c.id === 'messageTime')!
    expect(col.value({ ...receivedRow, messageTime }, t, ctx)).toMatch(/2012/)
  })
})

describe('feed column registries', () => {
  it('exposes the sent columns in their documented default order', () => {
    // Independent literals, not derived from the constant under test, so a reordering or a dropped column is
    // a failing test rather than a silently-agreeing tautology.
    expect(SENT_COLUMNS.map((c) => c.id)).toEqual([
      'time',
      'sender',
      'receiver',
      'messageTime',
      'controlId',
      'patientId',
      'type',
      'bytes',
      'ack',
    ])
    // Deliberately not the same list: 'messageTime', 'receiver' and 'patientId' are registered but opt out
    // of being visible by default.
    expect(DEFAULT_SENT_COLUMN_IDS).toEqual(['time', 'sender', 'controlId', 'type', 'bytes', 'ack'])
  })

  it('exposes the received columns, now identical to the sent set', () => {
    expect(RECEIVED_COLUMNS.map((c) => c.id)).toEqual([
      'time',
      'sender',
      'receiver',
      'messageTime',
      'controlId',
      'patientId',
      'type',
      'bytes',
      'ack',
    ])
    expect(DEFAULT_RECEIVED_COLUMN_IDS).toEqual([
      'time',
      'sender',
      'controlId',
      'type',
      'bytes',
      'ack',
    ])
  })

  it('keeps the two registries agreeing, so a shared column is never written twice', () => {
    // The title of the test above states this and never checks it: each registry is pinned to its own literal,
    // so adding a column to one side and updating only that side's literal passes. Asserted between the two
    // production values rather than against a third literal — the literals pin what the columns are, this pins
    // that the sides agree, and only this one fails at the moment they stop agreeing.
    //
    // A column that genuinely belongs to one direction is not an exception to route around: the registries
    // differ by wire-time label, timestamp source and ack render, never by which columns exist. The fix when
    // this fails is a factory in shared/feedColumns.ts, not a second definition.
    expect(RECEIVED_COLUMNS.map((c) => c.id)).toEqual(SENT_COLUMNS.map((c) => c.id))
    expect(DEFAULT_RECEIVED_COLUMN_IDS).toEqual(DEFAULT_SENT_COLUMN_IDS)
  })

  it('gives every column a unique id, a label key, and a text value', () => {
    // `value` is required rather than merely conventional, and this is the gate behind the type: a column is
    // what the feed *shows*, what the settings panel *lists*, and what the filter *searches*, and the third
    // of those is the one a new column can silently omit. `render` stays optional — decoration, not identity.
    for (const registry of [SENT_COLUMNS, RECEIVED_COLUMNS]) {
      const ids = registry.map((c) => c.id)
      expect(new Set(ids).size).toBe(ids.length)
      for (const col of registry) {
        expect(col.labelKey).toMatch(/^columns\./)
        expect(typeof col.value).toBe('function')
      }
    }
  })

  it('makes every column produce a string, so a filter never searches "[object Object]"', () => {
    // The defect this replaces: matching against `render` gave `[object Object]` for exactly the two
    // acknowledgement columns — the ones most worth searching. Asserting the *type* rather than a particular
    // text keeps this true for columns that do not exist yet.
    const t = ((key: string) => key) as unknown as TFunction
    const ctx = { patientIdDisplay: 'full' } as const

    for (const col of SENT_COLUMNS) {
      expect(typeof col.value(sentRow, t, ctx)).toBe('string')
    }
    for (const col of RECEIVED_COLUMNS) {
      expect(typeof col.value(receivedRow, t, ctx)).toBe('string')
    }
  })

  /**
   * The received feed names the code it sent, as the sent feed names the one it read back. It said only "sent",
   * which hid the rows worth finding — a message this receiver refused went back AE and read exactly like one it
   * accepted.
   */
  it.each([
    ['AA', 'text-ok'],
    ['AE', 'text-err'],
    ['AR', 'text-err'],
    ['NoAck', 'text-muted'],
  ] as const)('shows the received acknowledgement %s as sent, coloured %s', (ack, colour) => {
    const t = ((key: string) => key) as unknown as TFunction
    const ctx = { patientIdDisplay: 'full' } as const
    const col = RECEIVED_COLUMNS.find((c) => c.id === 'ack')!
    const row = { ...receivedRow, ack }

    expect(col.value(row, t, ctx)).toBe(ack)
    const cell = col.render!(row, t, ctx) as ReactElement<{ className: string; children: string }>
    expect(cell.props.className).toBe(colour)
    expect(cell.props.children).toBe(ack)
  })

  it('colours an acknowledgement code by one rule in both directions', () => {
    const t = ((key: string) => key) as unknown as TFunction
    const ctx = { patientIdDisplay: 'full' } as const
    const sentAck = SENT_COLUMNS.find((c) => c.id === 'ack')!
    const receivedAck = RECEIVED_COLUMNS.find((c) => c.id === 'ack')!

    for (const ack of ['AA', 'AE', 'AR', 'NoAck'] as const) {
      const sent = sentAck.render!({ ...sentRow, ack }, t, ctx) as ReactElement<{
        className: string
      }>
      const received = receivedAck.render!({ ...receivedRow, ack }, t, ctx) as ReactElement<{
        className: string
      }>
      expect(received.props.className).toBe(sent.props.className)
    }
  })
})

// A tiny registry to test the pure helpers without pulling in JSX renderers.
const reg: FeedColumnDef<{ x: number }>[] = [
  { id: 'a', labelKey: 'columns.a', value: (r) => String(r.x) },
  { id: 'b', labelKey: 'columns.b', value: (r) => String(r.x) },
  { id: 'c', labelKey: 'columns.c', value: (r) => String(r.x) },
]

describe('resolveColumns', () => {
  it('selects and orders columns by the visible id list', () => {
    expect(resolveColumns(reg, ['c', 'a']).map((c) => c.id)).toEqual(['c', 'a'])
  })

  it('drops ids the registry no longer knows', () => {
    expect(resolveColumns(reg, ['a', 'gone', 'b']).map((c) => c.id)).toEqual(['a', 'b'])
  })

  it('falls back to the full registry when nothing resolves, so a feed is never column-less', () => {
    expect(resolveColumns(reg, []).map((c) => c.id)).toEqual(['a', 'b', 'c'])
    expect(resolveColumns(reg, ['only-unknown']).map((c) => c.id)).toEqual(['a', 'b', 'c'])
  })
})

describe('copyColumnsAcross', () => {
  it('keeps the source order but only ids the target registry has', () => {
    // A synthetic registry, because no *real* column is exclusive to one side any more — the routing pair
    // closed the last gap. What the filter still does is drop an id the target does not know, which is now
    // mostly a column removed since a config was saved.
    expect(copyColumnsAcross(reg, ['c', 'gone', 'a'])).toEqual(['c', 'a'])
  })

  it('returns empty when the two share nothing (caller then leaves the target unchanged)', () => {
    expect(copyColumnsAcross(reg, ['gone', 'other'])).toEqual([])
  })
})
