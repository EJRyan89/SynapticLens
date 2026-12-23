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

/**
 * Add `incoming` rows to one source's chronological bucket, dropping any the bucket already holds.
 *
 * A row reaches a feed two ways — pushed live, and read back after a connection that was not up — and the two
 * overlap: the backend records a row before it is pushed, so a read taken while a batch is in flight returns rows
 * that batch will deliver again. Rows are matched on `_key`, which each direction builds the same way from both.
 *
 * **Returns `bucket` itself when nothing is new**, so a re-read that finds what is already shown leaves the
 * memoized feed untouched. Appends when everything new is no older than the bucket's last row, which is every live
 * batch; otherwise sorts the union on `_t`, stably, which is what a read-back of rows older than a push needs.
 */
export function mergeIntoBucket<Row extends { _key: string; _t: number }>(
  bucket: Row[],
  incoming: readonly Row[],
): Row[] {
  if (incoming.length === 0) return bucket
  // A row arriving twice carries the same instant both times, so only the bucket's tail from the oldest incoming
  // instant on can hold a duplicate. Walking just that keeps a live batch's cost independent of how much the
  // retention policy holds — under `unlimited`, that is everything since the stream started.
  const oldest = Math.min(...incoming.map((r) => r._t))
  const held = new Set<string>()
  for (let i = bucket.length - 1; i >= 0 && bucket[i]._t >= oldest; i--) held.add(bucket[i]._key)
  const fresh: Row[] = []
  for (const r of incoming) {
    if (held.has(r._key)) continue
    held.add(r._key)
    fresh.push(r)
  }
  if (fresh.length === 0) return bucket
  const merged = [...bucket, ...fresh]
  const last = bucket.length > 0 ? bucket[bucket.length - 1]._t : -Infinity
  const inOrder = fresh.every((r, i) => r._t >= (i === 0 ? last : fresh[i - 1]._t))
  return inOrder ? merged : merged.sort((a, b) => a._t - b._t)
}
