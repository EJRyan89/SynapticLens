/** How a feed bounds the rows it retains, to keep memory in check during long or looping runs. */
export type FeedBufferMode = 'unlimited' | 'messages' | 'time' | 'memory'

/**
 * A feed's retention policy. All three bound values are carried (not just the active mode's) so switching modes
 * in the UI preserves each one's last value.
 */
export interface FeedBufferPolicy {
  mode: FeedBufferMode
  /** `messages` mode: keep the last N rows. */
  messages: number
  /** `time` mode: keep rows from the last N minutes. */
  minutes: number
  /** `memory` mode: keep the newest rows whose total byte size fits this many megabytes. */
  megabytes: number
}

/**
 * The default retention policy: keep the last 1000 messages. This equals the feed's on-screen render cap
 * (`FEED_CAP`), so the default retains exactly what was already visible — the previously-unbounded buckets are
 * now bounded with no change a user can see.
 */
export const DEFAULT_FEED_BUFFER: FeedBufferPolicy = {
  mode: 'messages',
  messages: 1000,
  minutes: 10,
  megabytes: 5,
}

const BYTES_PER_MB = 1024 * 1024

/**
 * Trim a feed bucket to its retention policy, keeping the newest rows. `rows` must be chronological (oldest
 * first), as the live feeds build them; `now` is the reference instant for `time` mode (passed in, not read from
 * the clock, so the result is deterministic and testable). Returns the *same array reference* when nothing is
 * dropped, so a memoized feed doesn't re-render on a no-op trim.
 */
export function trimFeedBucket<Row extends { _t: number; byteLength: number }>(
  rows: Row[],
  policy: FeedBufferPolicy,
  now: number,
): Row[] {
  switch (policy.mode) {
    case 'messages': {
      // Whole rows, and never fewer than the newest one — the promise the other two modes keep. The settings
      // field commits `0` on its way to a larger number, and a settings file can be edited by hand.
      const keep = Math.max(1, Math.trunc(policy.messages))
      return rows.length > keep ? rows.slice(rows.length - keep) : rows
    }

    case 'time': {
      const cutoff = now - policy.minutes * 60_000
      // Chronological, so the kept rows are a suffix — find the first row still within the window.
      const start = rows.findIndex((r) => r._t >= cutoff)
      if (start <= 0) {
        // start === 0: all within the window. start === -1: none are, but keep the newest row so the feed
        // never blanks out while traffic is flowing (memory can't grow without ingest anyway).
        return start === 0 ? rows : rows.slice(rows.length - 1)
      }
      return rows.slice(start)
    }

    case 'memory': {
      const budget = policy.megabytes * BYTES_PER_MB
      let used = 0
      // Walk newest→oldest, keeping rows until the budget is spent; always keep at least the newest row so a
      // single oversized message can't blank the feed.
      let start = rows.length
      for (let i = rows.length - 1; i >= 0; i--) {
        used += rows[i].byteLength
        if (used > budget && i < rows.length - 1) {
          start = i + 1
          break
        }
        start = i
      }
      return start > 0 ? rows.slice(start) : rows
    }

    case 'unlimited':
    default:
      return rows
  }
}
