/**
 * An instant as a person reads it: the time alone when it is today, the date as well when it is not.
 *
 * A time with no date is read as today. That is right for a live feed and wrong for anything replayed or
 * imported — a capture's MSH-7 can be years old, and the NIST IPEC sample's reads as this afternoon without its
 * date. So the date is left out only when leaving it out is true.
 *
 * The system locale, like every other `toLocale*` call in the renderer. `now` is a parameter so a test can say
 * what "today" is.
 */
export function formatInstant(iso: string, now: Date = new Date()): string {
  const at = new Date(iso)
  return sameLocalDay(at, now) ? at.toLocaleTimeString() : at.toLocaleString()
}

/**
 * A first-to-last span, dated on the same terms as {@link formatInstant}.
 *
 * A span within one earlier day names that day once rather than on both ends. A span crossing midnight dates both
 * ends even when it ends today, since a bare time on the far end would read as the same day as the start.
 */
export function formatInstantRange(first: string, last: string, now: Date = new Date()): string {
  const from = new Date(first)
  const to = new Date(last)
  if (!sameLocalDay(from, to)) return `${from.toLocaleString()} – ${to.toLocaleString()}`

  const times = `${from.toLocaleTimeString()} – ${to.toLocaleTimeString()}`
  return sameLocalDay(from, now) ? times : `${from.toLocaleDateString()} ${times}`
}

function sameLocalDay(a: Date, b: Date): boolean {
  return (
    a.getFullYear() === b.getFullYear() &&
    a.getMonth() === b.getMonth() &&
    a.getDate() === b.getDate()
  )
}
