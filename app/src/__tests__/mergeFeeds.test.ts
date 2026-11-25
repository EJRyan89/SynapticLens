import { describe, it, expect } from 'vitest'
import { mergeFeedBuckets } from '../shared/mergeFeeds.js'

const row = (id: string, t: number) => ({ _key: `${id}-${t}`, _t: t })

describe('mergeFeedBuckets (aggregate feed merge)', () => {
  it('interleaves buckets by instant', () => {
    const merged = mergeFeedBuckets([[row('a', 10), row('a', 30)], [row('b', 20)]], 100)
    expect(merged.map((r) => r._key)).toEqual(['a-10', 'b-20', 'a-30'])
  })

  it('keeps the newest `cap` rows overall', () => {
    const a = [row('a', 1), row('a', 3), row('a', 5)]
    const b = [row('b', 2), row('b', 4), row('b', 6)]
    expect(mergeFeedBuckets([a], 6)).toHaveLength(3) // sanity: under the cap, nothing is dropped
    expect(mergeFeedBuckets([a, b], 2).map((r) => r._key)).toEqual(['a-5', 'b-6'])
  })

  it('bounds the work per bucket, not just the result', () => {
    // Each bucket is sliced to `cap` *before* merging, so the array actually sorted stays proportional to
    // cap × sources however long a stream has been looping. A 10k-row bucket must not produce a 10k sort.
    const long = Array.from({ length: 10_000 }, (_, i) => row('a', i))
    const merged = mergeFeedBuckets([long, [row('b', 9_999.5)]], 3)
    expect(merged.map((r) => r._key)).toEqual(['a-9998', 'a-9999', 'b-9999.5'])
  })

  it('does not mutate the caller-owned buckets', () => {
    // The buckets are React state; sorting them in place would mutate state and lose the reference
    // stability the single-stream view depends on.
    const a = [row('a', 3), row('a', 1)]
    const before = a.slice()
    mergeFeedBuckets([a], 100)
    expect(a).toEqual(before)
  })

  it('keeps rows sharing an instant in bucket order rather than reordering them', () => {
    const merged = mergeFeedBuckets([[row('a', 5)], [row('b', 5)], [row('c', 5)]], 100)
    expect(merged.map((r) => r._key)).toEqual(['a-5', 'b-5', 'c-5'])
  })
})
