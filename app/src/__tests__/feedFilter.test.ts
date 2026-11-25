import { describe, it, expect } from 'vitest'
import { renderHook, act } from '@testing-library/react'
import { parseFilterTerms, matchesFeedFilter, useFeedFilter } from '../shared/feedFilter.js'
import type { FeedColumnDef, FeedRenderContext } from '../shared/feedColumns.js'
import type { TFunction } from 'i18next'

interface Row {
  type: string
  sender: string
  ack: string
}

// The registry under test. `ack` carries a `render` as well, standing in for the one real column that
// decorates its text — the filter must still match on the plain value behind the decoration.
const defs: FeedColumnDef<Row>[] = [
  { id: 'type', labelKey: 'columns.type', value: (r) => r.type },
  { id: 'sender', labelKey: 'columns.sender', value: (r) => r.sender },
  { id: 'ack', labelKey: 'columns.ack', value: (r) => r.ack, render: (r) => `<${r.ack}>` },
]

const t = ((k: string) => k) as unknown as TFunction
const ctx: FeedRenderContext = { patientIdDisplay: 'full' }

const row: Row = { type: 'ADT^A01', sender: 'EPIC|HOSP', ack: 'AA' }
const match = (query: string, r: Row = row) =>
  matchesFeedFilter(r, defs, t, ctx, parseFilterTerms(query))

describe('parseFilterTerms', () => {
  it('lower-cases and splits on whitespace, dropping empties', () => {
    expect(parseFilterTerms('  ADT   A01 ')).toEqual(['adt', 'a01'])
  })

  it('reports no terms for an empty or whitespace-only query, which is what "no filter" means', () => {
    // The single place that decision is made — every caller asks this rather than testing the raw string.
    expect(parseFilterTerms('')).toEqual([])
    expect(parseFilterTerms('   \t ')).toEqual([])
  })
})

describe('matchesFeedFilter', () => {
  it('matches everything when there are no terms', () => {
    expect(match('')).toBe(true)
    expect(match('   ')).toBe(true)
  })

  it('matches case-insensitively', () => {
    expect(match('adt^a01')).toBe(true)
    expect(match('ADT^A01')).toBe(true)
    expect(match('epic')).toBe(true)
  })

  it('requires every term to match, not just one', () => {
    // AND, so narrowing works by adding words — the behaviour a search box trains people to expect.
    expect(match('adt epic')).toBe(true)
    expect(match('adt nothere')).toBe(false)
  })

  it('matches terms found in different columns', () => {
    expect(match('a01 hosp')).toBe(true)
  })

  it('does not let a term span two columns', () => {
    // 'ADT^A01' and 'EPIC|HOSP' are adjacent values; concatenating them must not manufacture a match that
    // exists in neither cell.
    expect(match('a01epic')).toBe(false)
  })

  it('matches a decorated column on its underlying text', () => {
    // `ack` renders a span; the filter reads `value`, so this is the case that a ReactNode-based matcher
    // would have failed on with "[object Object]".
    expect(match('aa')).toBe(true)
  })

  it('ignores columns that are not in the supplied set', () => {
    // The caller passes only the *visible* columns, so hiding a column takes its content out of the search.
    const visibleOnly = defs.filter((d) => d.id === 'type')
    expect(matchesFeedFilter(row, visibleOnly, t, ctx, parseFilterTerms('epic'))).toBe(false)
    expect(matchesFeedFilter(row, visibleOnly, t, ctx, parseFilterTerms('adt'))).toBe(true)
  })
})

describe('useFeedFilter', () => {
  const rows: Row[] = [
    row,
    { type: 'ORU^R01', sender: 'LAB|HOSP', ack: 'AE' },
    { type: 'ADT^A03', sender: 'EPIC|HOSP', ack: 'AA' },
  ]

  it('returns the rows array *by reference* while no filter is active', () => {
    // Load-bearing, not an optimization detail: MessageFeed is memoized, so a filter that rebuilt the array on
    // every batch would defeat the memoization the per-source bucketing exists to preserve. The unfiltered
    // path must be a pass-through.
    const { result } = renderHook(() => useFeedFilter(defs, t, ctx))

    expect(result.current.active).toBe(false)
    expect(result.current.apply(rows)).toBe(rows)
  })

  it('narrows to the matching rows once a query is set, and reports itself active', () => {
    const { result } = renderHook(() => useFeedFilter(defs, t, ctx))

    act(() => result.current.setQuery('adt'))

    expect(result.current.active).toBe(true)
    expect(result.current.apply(rows).map((r) => r.type)).toEqual(['ADT^A01', 'ADT^A03'])
  })

  it('treats a whitespace-only query as no filter at all', () => {
    const { result } = renderHook(() => useFeedFilter(defs, t, ctx))

    act(() => result.current.setQuery('   '))

    expect(result.current.active).toBe(false)
    expect(result.current.apply(rows)).toBe(rows)
  })

  it('restores every row when the query is cleared', () => {
    const { result } = renderHook(() => useFeedFilter(defs, t, ctx))

    act(() => result.current.setQuery('oru'))
    expect(result.current.apply(rows)).toHaveLength(1)

    act(() => result.current.setQuery(''))
    expect(result.current.apply(rows)).toBe(rows)
  })
})
