import { useEffect, type Dispatch, type RefObject, type SetStateAction } from 'react'
import { trimFeedBucket, type FeedBufferPolicy } from './feedBuffer.js'

/**
 * Re-trim every feed bucket when the buffer policy changes.
 *
 * Shared because it is not direction-specific: the sent and received stream views each carried an identical
 * copy, the receiver's even labelled "mirror of the Simulator side" — an acknowledged duplicate that nothing
 * enforced. Tightening a policy has to shrink what is already on screen, not just what arrives next.
 *
 * `policyRef` rather than the policy itself inside the updater: the effect keys on a derived string so it fires
 * only on a real policy change, and reading the ref keeps the trim using the current values without adding them
 * to the dependency list.
 *
 * Returns `prev` unchanged when nothing was trimmed, so an unaffected policy change re-renders nothing.
 */
export function useFeedPolicyTrim<Row extends { _t: number; byteLength: number }>(
  policy: FeedBufferPolicy,
  policyRef: RefObject<FeedBufferPolicy>,
  setFeeds: Dispatch<SetStateAction<Record<string, Row[]>>>,
): void {
  const policyKey = `${policy.mode}:${policy.messages}:${policy.minutes}:${policy.megabytes}`

  useEffect(() => {
    setFeeds((prev) => {
      const now = Date.now()
      let changed = false
      const next: Record<string, Row[]> = {}
      for (const [id, bucket] of Object.entries(prev)) {
        next[id] = trimFeedBucket(bucket, policyRef.current, now)
        if (next[id] !== bucket) {
          changed = true
        }
      }
      return changed ? next : prev
    })
    // `policyKey` is what this effect is actually keyed on; the other two are listed because the rule requires
    // it and they cost nothing — a ref object and a `setState` dispatch both have stable identities, so neither
    // can re-fire the effect. Listing them is free, which is why it is preferable to silencing the rule.
  }, [policyKey, policyRef, setFeeds])
}
