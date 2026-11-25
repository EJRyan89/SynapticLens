import { describe, it, expect } from 'vitest'
import { trimFeedBucket, DEFAULT_FEED_BUFFER, type FeedBufferPolicy } from '../shared/feedBuffer.js'

// A row is chronological by _t; byteLength drives the memory mode. Minimal shape for the pure trimmer.
const row = (t: number, bytes = 100) => ({ _t: t, byteLength: bytes, _key: `${t}` })
const rows = (n: number, bytes = 100) => Array.from({ length: n }, (_, i) => row(i, bytes))

const policy = (over: Partial<FeedBufferPolicy>): FeedBufferPolicy => ({
  ...DEFAULT_FEED_BUFFER,
  ...over,
})

describe('trimFeedBucket', () => {
  it('the default keeps the last 1000 (matching the render cap, so the leak is fixed invisibly)', () => {
    expect(DEFAULT_FEED_BUFFER).toEqual({
      mode: 'messages',
      messages: 1000,
      minutes: 10,
      megabytes: 5,
    })
    const r = rows(1200)
    expect(trimFeedBucket(r, DEFAULT_FEED_BUFFER, 0)).toHaveLength(1000)
  })

  describe('messages mode', () => {
    it('keeps the newest N', () => {
      const r = rows(5)
      const out = trimFeedBucket(r, policy({ mode: 'messages', messages: 2 }), 0)
      expect(out.map((x) => x._t)).toEqual([3, 4])
    })

    it('returns the same reference when already within the cap', () => {
      const r = rows(2)
      expect(trimFeedBucket(r, policy({ mode: 'messages', messages: 5 }), 0)).toBe(r)
    })

    // The settings field commits what is typed, `0` on the way to `0.5` included, and a settings file can be
    // edited by hand; neither may blank a feed, which is the promise the other two modes already keep.
    it('keeps the newest row for a bound below one', () => {
      const r = rows(3)
      expect(
        trimFeedBucket(r, policy({ mode: 'messages', messages: 0 }), 0).map((x) => x._t),
      ).toEqual([2])
      expect(
        trimFeedBucket(r, policy({ mode: 'messages', messages: -4 }), 0).map((x) => x._t),
      ).toEqual([2])
    })

    it('keeps whole rows for a fractional bound', () => {
      const r = rows(5)
      expect(
        trimFeedBucket(r, policy({ mode: 'messages', messages: 2.7 }), 0).map((x) => x._t),
      ).toEqual([3, 4])
    })
  })

  describe('time mode', () => {
    // now = 10 min in ms; window = 5 min → cutoff at 5 min. Rows at 0..9 minutes.
    const now = 10 * 60_000
    const minuteRows = Array.from({ length: 10 }, (_, i) => row(i * 60_000))

    it('keeps only rows within the window', () => {
      const out = trimFeedBucket(minuteRows, policy({ mode: 'time', minutes: 5 }), now)
      expect(out.map((x) => x._t / 60_000)).toEqual([5, 6, 7, 8, 9]) // 5 min and newer
    })

    it('returns the same reference when every row is within the window', () => {
      const r = minuteRows
      expect(trimFeedBucket(r, policy({ mode: 'time', minutes: 100 }), now)).toBe(r)
    })

    it('keeps the newest row even when all are older than the window (feed never blanks)', () => {
      const out = trimFeedBucket(minuteRows, policy({ mode: 'time', minutes: 1 }), 100 * 60_000)
      expect(out.map((x) => x._t / 60_000)).toEqual([9])
    })
  })

  describe('memory mode', () => {
    it('keeps the newest rows that fit the byte budget', () => {
      // 5 rows × 0.4 MB = 2.0 MB; a 1 MB budget holds the newest 2 (0.8 MB), a 3rd would exceed it.
      const mb = 0.4 * 1024 * 1024
      const r = rows(5, mb)
      const out = trimFeedBucket(r, policy({ mode: 'memory', megabytes: 1 }), 0)
      expect(out.map((x) => x._t)).toEqual([3, 4])
    })

    it('keeps at least the newest row even if it alone exceeds the budget', () => {
      const huge = 10 * 1024 * 1024
      const r = rows(3, huge)
      const out = trimFeedBucket(r, policy({ mode: 'memory', megabytes: 1 }), 0)
      expect(out.map((x) => x._t)).toEqual([2])
    })

    it('returns the same reference when the whole bucket fits', () => {
      const r = rows(3, 100)
      expect(trimFeedBucket(r, policy({ mode: 'memory', megabytes: 5 }), 0)).toBe(r)
    })
  })

  describe('unlimited mode', () => {
    it('returns the bucket untouched, by reference', () => {
      const r = rows(10_000)
      expect(trimFeedBucket(r, policy({ mode: 'unlimited' }), 0)).toBe(r)
    })
  })
})
