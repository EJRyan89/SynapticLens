import { useCallback, useMemo, useState } from 'react'
import type { TFunction } from 'i18next'
import type { FeedColumnDef, FeedRenderContext } from './feedColumns.js'

/**
 * Free-text narrowing for the live feeds, shared by the Simulator and the Receiver.
 *
 * Searching a message feed is not direction-specific — a control id or a message type means the same thing
 * whichever way the message travelled — so this lives here rather than twice, exactly as the feed column
 * factories beside it do.
 *
 * The search runs over the **visible** columns' text, so hiding a column takes its content out of the search.
 * That keeps the box honest: every row it returns contains the query somewhere the reader can see, and the
 * scope is adjusted with a control the user already has.
 */

/**
 * Split a raw query into the terms a row must contain.
 *
 * Lower-cased here rather than at every comparison, and empty segments dropped so leading, trailing and
 * repeated spaces do not manufacture a term that matches nothing. **An empty result is what "no filter" means**
 * — every caller asks this rather than testing the raw string, so the whitespace-only case cannot be handled
 * one way in the predicate and another in the UI.
 */
export function parseFilterTerms(query: string): string[] {
  return query
    .toLowerCase()
    .split(/\s+/)
    .filter((term) => term !== '')
}

/**
 * Whether a row matches every term, looking only at the columns it is given.
 *
 * **All terms must match (AND), each independently of the others**, so narrowing works by adding words — what
 * a search box trains people to expect. The terms need not share a column: `adt lab` finds an ADT from the lab.
 *
 * Cells are joined with a newline, which no term can contain (terms are whitespace-split), so two adjacent
 * cells cannot combine into a match that exists in neither.
 */
export function matchesFeedFilter<Row>(
  row: Row,
  defs: FeedColumnDef<Row>[],
  t: TFunction,
  ctx: FeedRenderContext,
  terms: string[],
): boolean {
  if (terms.length === 0) {
    return true
  }
  const haystack = defs
    .map((def) => def.value(row, t, ctx))
    .join('\n')
    .toLowerCase()
  return terms.every((term) => haystack.includes(term))
}

/** What {@link useFeedFilter} hands back to a view. */
export interface FeedFilter<Row> {
  query: string
  setQuery: (next: string) => void
  /** True once the query holds at least one term — the single answer to "is the feed being narrowed". */
  active: boolean
  /** The matching rows, or `rows` itself when no filter is active. */
  apply: (rows: Row[]) => Row[]
}

/**
 * The filter state a live view owns, and the predicate built from it.
 *
 * Deliberately **in-memory and per-tab**, like the aggregate toggle beside it: a view mode rather than a
 * persisted setting, so nothing is added to the settings tree.
 *
 * `apply` returns the **same array reference** when no filter is active, and that is load-bearing rather than
 * a micro-optimization: `MessageFeed` is memoized, and a filter that rebuilt the array on every ~100ms batch
 * would defeat the memoization the per-source bucketing exists to preserve — for every user, including the
 * ones who never type in the box.
 */
export function useFeedFilter<Row>(
  defs: FeedColumnDef<Row>[],
  t: TFunction,
  ctx: FeedRenderContext,
): FeedFilter<Row> {
  const [query, setQuery] = useState('')
  const terms = useMemo(() => parseFilterTerms(query), [query])

  const apply = useCallback(
    (rows: Row[]) =>
      terms.length === 0 ? rows : rows.filter((r) => matchesFeedFilter(r, defs, t, ctx, terms)),
    [defs, t, ctx, terms],
  )

  return { query, setQuery, active: terms.length > 0, apply }
}
