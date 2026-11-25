/**
 * Merge per-source live-feed buckets (one per stream / receiver) into a single chronological view,
 * bounded by `cap`.
 *
 * The buckets grow for as long as a stream runs, so merging them whole would do work proportional to the
 * run length on every batch (~100ms). Each bucket is already chronological, so only its last `cap` rows can
 * possibly survive the final cap — slicing first makes the cost depend on `cap` and the number of sources,
 * never on how long the app has been running.
 *
 * Rows are compared on the pre-parsed `_t` instant rather than their ISO string: `…:00.5Z` sorts *before*
 * `…:00Z` lexicographically, because `'.'` < `'Z'`. The sort is stable and the caller passes buckets in a
 * deterministic order, so rows sharing an instant keep a fixed order instead of jittering between renders.
 */
export function mergeFeedBuckets<Row extends { _t: number }>(buckets: Row[][], cap: number): Row[] {
  const merged = buckets.flatMap((bucket) =>
    bucket.length > cap ? bucket.slice(bucket.length - cap) : bucket,
  )
  merged.sort((a, b) => a._t - b._t)
  return merged.length > cap ? merged.slice(merged.length - cap) : merged
}
