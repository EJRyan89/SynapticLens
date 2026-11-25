import { describe, it, expect } from 'vitest'
import { formatInstant, formatInstantRange } from '../shared/formatInstant.js'

/**
 * Which form an instant takes, not how the locale spells it.
 *
 * Every date is built with the *local* constructor and handed over as an ISO string, so "today" means the same day
 * whatever time zone the suite runs in — an instant written as a UTC literal is yesterday or tomorrow somewhere. The
 * expected text comes from the same `toLocale*` calls the formatter makes because the locale's spelling is not the
 * subject; which of them is chosen is.
 */
const NOW = new Date(2026, 8, 29, 15, 0, 0)
const iso = (...parts: [number, number, number, number, number, number]) =>
  new Date(...parts).toISOString()

describe('formatInstant', () => {
  it('shows only the time for an instant today', () => {
    const at = iso(2026, 8, 29, 9, 30, 0)
    expect(formatInstant(at, NOW)).toBe(new Date(at).toLocaleTimeString())
  })

  it('shows the date as well for an instant on any other day', () => {
    // The NIST IPEC sample's MSH-7. Time alone read as "today", which is the defect.
    const at = iso(2012, 11, 5, 15, 53, 33)
    const shown = formatInstant(at, NOW)

    expect(shown).toBe(new Date(at).toLocaleString())
    expect(shown).toContain('2012')
  })
})

describe('formatInstantRange', () => {
  it('shows two times and no date for a range within today', () => {
    const first = iso(2026, 8, 29, 9, 0, 0)
    const last = iso(2026, 8, 29, 10, 0, 0)

    expect(formatInstantRange(first, last, NOW)).toBe(
      `${new Date(first).toLocaleTimeString()} – ${new Date(last).toLocaleTimeString()}`,
    )
  })

  it('names the date once for a range within one earlier day', () => {
    const first = iso(2012, 11, 5, 15, 53, 33)
    const last = iso(2012, 11, 5, 16, 10, 0)
    const shown = formatInstantRange(first, last, NOW)

    expect(shown).toBe(
      `${new Date(first).toLocaleDateString()} ${new Date(first).toLocaleTimeString()} – ${new Date(last).toLocaleTimeString()}`,
    )
    expect(shown.split('2012')).toHaveLength(2)
  })

  it('dates both ends of a range that crosses midnight', () => {
    // Even one ending today: a bare time on the far end would read as the same day as the start.
    const first = iso(2026, 8, 28, 23, 0, 0)
    const last = iso(2026, 8, 29, 1, 0, 0)

    expect(formatInstantRange(first, last, NOW)).toBe(
      `${new Date(first).toLocaleString()} – ${new Date(last).toLocaleString()}`,
    )
  })
})
