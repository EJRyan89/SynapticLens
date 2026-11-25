import { describe, it, expect } from 'vitest'
import { DEFAULT_DELIMITERS, type Hl7Delimiters } from '../shared/hl7Delimiters.js'
import { namedEscapes, splitEscapeRuns } from '../shared/hl7EscapeRuns.js'

const d = DEFAULT_DELIMITERS

/** The delimiters of a message that declares its own, proving the scan is not pinned to the usual set. */
const declared: Hl7Delimiters = {
  field: '!',
  component: '@',
  repetition: '#',
  escape: '$',
  subcomponent: '%',
}

describe('splitEscapeRuns', () => {
  it('returns nothing at all for empty text', () => {
    // Rather than one empty data run, which every caller would then have to render as an empty span.
    expect(splitEscapeRuns('', d)).toEqual([])
  })

  it('returns text with no escape character as a single data run', () => {
    // The common case, and the one worth keeping cheap: a field value with nothing to name renders as one
    // string rather than as a span per character.
    expect(splitEscapeRuns('Smith^John', d)).toEqual([{ kind: 'data', text: 'Smith^John' }])
  })

  it('splits a named sequence out of the text around it', () => {
    expect(splitEscapeRuns('first\\.br\\second', d)).toEqual([
      { kind: 'data', text: 'first' },
      { kind: 'escape', text: '\\.br\\', name: 'Line break' },
      { kind: 'data', text: 'second' },
    ])
  })

  it('carries the escape delimiters in the run text and looks the name up without them', () => {
    // The offset that turns `\.br\` into the lookup key `.br` is the whole reason this scan is in one place: a
    // caller slicing it itself is a caller that can be off by one and caption the wrong sequence.
    expect(splitEscapeRuns('\\F\\', d)).toEqual([
      { kind: 'escape', text: '\\F\\', name: 'Escaped field separator' },
    ])
  })

  it('reports a well-formed sequence it cannot name with a null name, not as data', () => {
    // `\Q9\` is defined by no edition. It is structurally an escape either way, so a caller can still colour
    // it; what it must not do is caption it. Folding it into data would lose the colour as well as the name.
    expect(splitEscapeRuns('a\\Q9\\b', d)).toEqual([
      { kind: 'data', text: 'a' },
      { kind: 'escape', text: '\\Q9\\', name: null },
      { kind: 'data', text: 'b' },
    ])
  })

  it('leaves an unterminated escape character as ordinary data', () => {
    // A lone escape character is malformed rather than an escape, and it stays *inside* its data run rather
    // than splitting one — otherwise a caller renders three spans where the text is one continuous value.
    expect(splitEscapeRuns('a\\b', d)).toEqual([{ kind: 'data', text: 'a\\b' }])
  })

  it('does not read a doubled escape character as an empty sequence', () => {
    // `\\` closes at the character straight after it opens, so its body is empty. A sequence needs at least
    // one character between the delimiters; `\E\` is how the standard escapes the escape character itself.
    expect(splitEscapeRuns('a\\\\b', d)).toEqual([{ kind: 'data', text: 'a\\\\b' }])
  })

  it('refuses to carry a run across any delimiter', () => {
    // The greedy-run bound. Two stray escape characters are exactly the opening and closing character a naive
    // scanner is looking for, so nothing but the format's own grammar — no delimiter inside a sequence — stops
    // it swallowing the separator between them. Every delimiter class has to hold that line, not only the
    // field separator that first exposed it.
    for (const between of [d.field, d.component, d.repetition, d.subcomponent]) {
      const text = `a\\b${between}c\\d`
      expect(splitEscapeRuns(text, d), `a run crossed ${between}`).toEqual([{ kind: 'data', text }])
    }
  })

  it('splits adjacent sequences into separate runs with no data between them', () => {
    expect(splitEscapeRuns('\\F\\\\S\\', d)).toEqual([
      { kind: 'escape', text: '\\F\\', name: 'Escaped field separator' },
      { kind: 'escape', text: '\\S\\', name: 'Escaped component separator' },
    ])
  })

  it('handles a sequence at the very start and at the very end', () => {
    expect(splitEscapeRuns('\\.br\\tail', d)).toEqual([
      { kind: 'escape', text: '\\.br\\', name: 'Line break' },
      { kind: 'data', text: 'tail' },
    ])
    expect(splitEscapeRuns('head\\.br\\', d)).toEqual([
      { kind: 'data', text: 'head' },
      { kind: 'escape', text: '\\.br\\', name: 'Line break' },
    ])
  })

  it('scans on the delimiters it is given rather than the standard ones', () => {
    // A message may declare any delimiters it likes and the backend parser honours that, so a scanner pinned
    // to `|^~\&` reads a convention instead of the message in front of it.
    expect(splitEscapeRuns('a$.br$b', declared)).toEqual([
      { kind: 'data', text: 'a' },
      { kind: 'escape', text: '$.br$', name: 'Line break' },
      { kind: 'data', text: 'b' },
    ])
    // And the standard escape character is nothing but data to that message.
    expect(splitEscapeRuns('a\\.br\\b', declared)).toEqual([{ kind: 'data', text: 'a\\.br\\b' }])
  })

  it('cannot open a run inside MSH-2, whatever that field declares', () => {
    // The parsed tree renders MSH-2 as an ordinary field value and deliberately carries no special case for
    // it. What makes that safe is structural rather than lucky: the character after the escape character in
    // MSH-2 *is* the subcomponent delimiter, by construction, so the delimiter bound above refuses the run.
    // Asserted for a declared set as well as the usual one, since the property is about the shape of the
    // field rather than about `^~\&`.
    expect(splitEscapeRuns('^~\\&', d)).toEqual([{ kind: 'data', text: '^~\\&' }])
    expect(splitEscapeRuns('@#$%', declared)).toEqual([{ kind: 'data', text: '@#$%' }])
  })
})

/**
 * The list behind the viewer's escape legend, which is where a sequence is named. One function for both views is
 * the point: the raw view and the parsed tree must list the same names.
 */
describe('namedEscapes', () => {
  it('lists each recognised sequence once, in the order it first appears', () => {
    const segments = [
      'MSH|^~\\&|App|Fac',
      'NTE|1|L|a\\F\\b\\.br\\c',
      'NTE|2|L|again\\.br\\ and \\F\\',
    ]

    expect(namedEscapes(segments, d)).toEqual([
      { text: '\\F\\', name: 'Escaped field separator' },
      { text: '\\.br\\', name: 'Line break' },
    ])
  })

  it('leaves out a sequence no edition names, rather than listing it without one', () => {
    // The same silence the viewer has always kept for `\Q9\`: it stays coloured, and nothing is invented for it.
    expect(namedEscapes(['NTE|1|L|a\\Q9\\b\\.br\\c'], d)).toEqual([
      { text: '\\.br\\', name: 'Line break' },
    ])
  })

  it('finds nothing in MSH-2, which declares the escape character rather than using it', () => {
    expect(namedEscapes(['MSH|^~\\&|App\\Fac|X'], d)).toEqual([])
    expect(namedEscapes(['MSH!@#$%!App!Fac', 'NTE!1!L!a$.br$b'], declared)).toEqual([
      { text: '$.br$', name: 'Line break' },
    ])
  })

  it('returns an empty list for a message with nothing to name', () => {
    expect(namedEscapes(['MSH|^~\\&|App|Fac', 'PID|1||12345'], d)).toEqual([])
  })
})
