import { describe, it, expect } from 'vitest'
import { measureAll, measureDocument, percentile } from '../../scripts/lib/doc-metrics.mjs'

// These figures exist to make documentation drift visible, so the arithmetic has to be right in the direction
// that flatters: a median computed over the wrong rows, or a table separator counted as content, would report
// a healthier file than the one on disk.

describe('percentile', () => {
  it('is nearest-rank, so a value in the set is always returned', () => {
    expect(percentile([10, 20, 30, 40], 50)).toBe(20)
    expect(percentile([10, 20, 30, 40], 90)).toBe(40)
    expect(percentile([10, 20, 30, 40], 100)).toBe(40)
  })

  it('answers 0 for an empty set rather than NaN', () => {
    expect(percentile([], 50)).toBe(0)
  })

  it('clamps a percentile at or below zero to the smallest element', () => {
    expect(percentile([10, 20, 30], 0)).toBe(10)
  })
})

describe('measureDocument', () => {
  it('counts table rows without the separator, which would otherwise pull the median down', () => {
    const doc = ['| a | b |', '|---|---|', '| one | two |', '| three | four |'].join('\n')
    const m = measureDocument('t.md', doc)
    expect(m.tableRows).toBe(3)
  })

  it('measures bytes as UTF-8, not characters', () => {
    // The em dash these documents use constantly is three bytes and one character.
    expect(measureDocument('t.md', '—').bytes).toBe(3)
    expect(measureDocument('t.md', '—').lines).toBe(1)
  })

  it('reads emphasis outside code, and ignores it inside', () => {
    const doc = [
      'A *real* italic and an _underscore_ one.',
      '',
      '`a * b * c` and `_x_` are code.',
    ].join('\n')
    const m = measureDocument('t.md', doc)
    expect(m.italicStar).toBe(1)
    expect(m.italicUnderscore).toBe(1)
  })

  it('does not read a fenced block as prose', () => {
    const doc = ['```sh', 'echo *glob* and _under_', '```', 'One *real* italic.'].join('\n')
    expect(measureDocument('t.md', doc).italicStar).toBe(1)
  })

  it('counts phrases that narrate the document own past', () => {
    const doc = 'This is no longer true, and it used to be handled elsewhere.'
    expect(measureDocument('t.md', doc).historyMarkers).toBe(2)
  })

  // The markers must stay narrow: a dated measurement and a rejected alternative are both supposed to survive,
  // and a wider pattern would report the documents for carrying exactly what the rules ask them to carry.
  it('does not count a measurement or a rejected alternative as history', () => {
    const doc =
      'Measured 2026-08-16 at 47% of runner spend. A structural check was considered and rejected, because it passes when a property is added.'
    expect(measureDocument('t.md', doc).historyMarkers).toBe(0)
  })

  // The rule banning these phrases has to name them, so without the use/mention split the metric reports the
  // one sentence in the repository that most wants to survive.
  it('does not count a phrase that is quoted rather than used', () => {
    const doc = 'A row states the constraint, never the repair — no "no longer", no "used to".'
    expect(measureDocument('t.md', doc).historyMarkers).toBe(0)
  })

  it('still counts the same phrase when it is used', () => {
    const doc = 'That approach is no longer taken here.'
    expect(measureDocument('t.md', doc).historyMarkers).toBe(1)
  })

  it('reports zeroes for a document with no table', () => {
    const m = measureDocument('t.md', 'Just prose.\n')
    expect(m.tableRows).toBe(0)
    expect(m.medianRow).toBe(0)
    expect(m.maxRow).toBe(0)
  })
})

describe('measureAll', () => {
  it('totals across documents', () => {
    const set = measureAll([
      { path: 'a.md', text: 'One *italic*.\n' },
      { path: 'b.md', text: 'It is no longer *so*.\n' },
    ])
    expect(set.rows.map((r) => r.path)).toEqual(['a.md', 'b.md'])
    expect(set.total.italicStar).toBe(2)
    expect(set.total.historyMarkers).toBe(1)
  })
})
