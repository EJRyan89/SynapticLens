import { describe, it, expect } from 'vitest'
import { cellsOf } from '../../scripts/lib/xlsx-cells.mjs'

// The RTMMS workbook writes an empty cell two ways: self-closing (`<c r="F6" s="4" />`) and as an empty inline
// string. A reader that only matches `<c …>…</c>` drops the self-closing form, and every column to its right
// shifts left — which is how the MDC importer silently lost 624 terms' unit lists. Cells are therefore placed by
// the column their `r` attribute names, never by their position among the cells that happen to be present.

describe('cellsOf (xlsx row reader)', () => {
  it('keeps self-closing empty cells in place instead of collapsing them', () => {
    const row =
      '<c r="A1" t="inlineStr"><is><t>Status</t></is></c>' +
      '<c r="B1" s="4" />' +
      '<c r="C1"><v>42</v></c>'

    // The bug: dropping B1 yields ['Status','42'], so '42' is read as if it were column B.
    expect(cellsOf(row)).toEqual(['Status', '', '42'])
  })

  it('places every cell at the column its r attribute names, including two-letter columns', () => {
    const row = '<c r="A2"><v>1</v></c><c r="C2"><v>3</v></c><c r="AA2"><v>27</v></c>'
    const cells = cellsOf(row)

    expect(cells[0]).toBe('1')
    expect(cells[2]).toBe('3')
    expect(cells[26]).toBe('27') // AA is the 27th column
    expect(cells[1]).toBe('') // a gap reads as empty, never as the next value
  })

  it('reads the empty-inline-string form as empty too', () => {
    const row =
      '<c r="A3" t="inlineStr"><is><t>x</t></is></c>' +
      '<c r="B3" t="inlineStr"><is><t></t></is></c>' +
      '<c r="C3" t="inlineStr"><is><t>y</t></is></c>'

    expect(cellsOf(row)).toEqual(['x', '', 'y'])
  })

  it('decodes XML entities in cell text', () => {
    const row =
      '<c r="A4" t="inlineStr"><is><t>a &amp; b &lt;c&gt; &quot;d&quot; &apos;e&apos;</t></is></c>'

    expect(cellsOf(row)[0]).toBe('a & b <c> "d" \'e\'')
  })

  // RTMMS writes the apostrophe in a UCUM code numerically, so this is the form the nomenclature actually
  // arrives in rather than a completeness exercise: `[arb'U]` is stated as `[arb&#39;U]` in 112 of the units
  // carrying a spelling, and reading it verbatim gave them a value no conformant message can match.
  it('decodes numeric character references, decimal and hex', () => {
    const row = '<c r="A6" t="inlineStr"><is><t>[arb&#39;U] &#x5B;hex&#x27;U&#x5D;</t></is></c>'

    expect(cellsOf(row)[0]).toBe("[arb'U] [hex'U]")
  })

  // `&amp;` resolves last, so an escaped entity stays text. Decoding it first would read `&amp;#39;` as an
  // apostrophe and invent a character the cell never held.
  it('does not re-decode an escaped entity', () => {
    const row = '<c r="A7" t="inlineStr"><is><t>&amp;#39; &amp;amp;</t></is></c>'

    expect(cellsOf(row)[0]).toBe('&#39; &amp;')
  })

  it('tolerates a trailing self-closing cell without inventing a value', () => {
    const row = '<c r="A5"><v>9</v></c><c r="B5" />'
    const cells = cellsOf(row)

    expect(cells[0]).toBe('9')
    expect(cells[1] ?? '').toBe('')
  })
})
