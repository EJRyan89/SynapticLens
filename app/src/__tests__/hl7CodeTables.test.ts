import { describe, it, expect } from 'vitest'
import {
  RANGE_CONVENTIONS,
  SYMBOL_CODES,
  appendixBodyColumns,
  expandRanges,
  isCode,
  isCommentary,
  readAppendixCodeTables,
  readChapterCodeTables,
  readsAsProse,
  stripAnnotation,
} from '../../scripts/lib/hl7-code-tables.mjs'
import { pageMargin } from '../../scripts/lib/hl7-table-rows.mjs'
import type { Hl7TableRow } from '../../scripts/lib/hl7-table-rows.d.mts'

// These guard the import that produces the validator's code tables. Every failure they catch is silent in the
// output: a truncated table looks exactly like a short one, and a range read literally looks exactly like a
// code. The source PDFs cannot be committed — HL7's licence forbids redistribution — so the fixtures are
// synthetic rows carrying the coordinates measured from the real pages, which is what makes them reproducible
// here at all.

/** One row of positioned cells, at the coordinates a real page would give. */
function row(page: number, y: number, cells: [number, string][]): Hl7TableRow {
  const built = cells.map(([x, text]) => ({ x, end: x + text.length * 5, text }))
  return {
    y,
    page,
    cells: built,
    text: built.map((c) => c.text).join(' '),
  }
}

describe('readChapterCodeTables', () => {
  // The defect this exists for. HL7 mirrors its margins, so a table continuing on the facing page begins ~36pt
  // further left. A reader that takes that as the row having escaped the table ends it there, leaving Table 0396
  // one value in v2.6 and 35 of ~200 in v2.5.1. Coordinates are the real ones:
  // the Value column sits at x=90 with Description at 136 on page 87, and the body at x=54 on page 88.
  it('keeps a table whose columns shift at a mirrored page break', () => {
    const { tables } = readChapterCodeTables([
      row(87, 128, [[257, 'HL7 Table 0396 - Coding system']]),
      row(87, 111, [
        [90, 'Value'],
        [136, 'Description'],
      ]),
      row(87, 96, [
        [90, 'ACR'],
        [136, 'American College of Radiology'],
      ]),
      row(88, 685, [
        [54, 'ART'],
        [100, 'WHO Adverse Reaction Terms'],
      ]),
      row(88, 664, [
        [54, 'ATC'],
        [100, 'American Type Culture Collection'],
      ]),
    ])

    expect(tables.get('0396')).toEqual(['ACR', 'ART', 'ATC'])
  })

  it('reads only HL7-defined tables, never user-defined ones', () => {
    const { tables } = readChapterCodeTables([
      row(1, 300, [[100, 'User-defined Table 0300 - Namespace ID']]),
      row(1, 288, [
        [90, 'Value'],
        [136, 'Description'],
      ]),
      row(1, 276, [
        [90, 'ANYTHING'],
        [136, 'a site chooses this'],
      ]),
    ])

    expect(tables.has('0300')).toBe(false)
  })

  // The chapter reading corroborates the appendix, so it has to admit what the appendix admits or every
  // recovered table comes back as a disagreement. It is worse than noise: a value the chapter cannot read ends
  // its table, so an unadmitted `L,M,N` would truncate 0301 to the codes above it.
  it('keeps a table whole across a row stating several codes', () => {
    const { tables } = readChapterCodeTables([
      row(1, 300, [[100, 'HL7 Table 0301 - Universal ID type']]),
      row(1, 288, [
        [90, 'Value'],
        [136, 'Description'],
      ]),
      row(1, 276, [
        [90, 'ISO'],
        [136, 'An International Standards Organization Object Identifier'],
      ]),
      row(1, 264, [
        [90, 'L,M,N'],
        [136, 'These are reserved for locally defined coding schemes.'],
      ]),
      row(1, 252, [
        [90, 'URI'],
        [136, 'Uniform Resource Identifier'],
      ]),
    ])

    expect(tables.get('0301')).toEqual(['ISO', 'L,M,N', 'URI'])
  })

  it('admits a symbol the table itself lists', () => {
    const { tables } = readChapterCodeTables([
      row(1, 300, [[100, 'HL7 Table 0505 - Cyclic Entry/Exit Indicator']]),
      row(1, 288, [
        [90, 'Value'],
        [136, 'Description'],
      ]),
      row(1, 276, [
        [90, '#'],
        [136, 'The last service request in a cyclic group.'],
      ]),
      row(1, 264, [
        [90, '*'],
        [136, 'The first service request in a cyclic group'],
      ]),
    ])

    expect(tables.get('0505')).toEqual(['#', '*'])
  })
})

describe('pageMargin', () => {
  it('reads the body margin and ignores the running head', () => {
    expect(
      pageMargin([
        row(88, 741, [[54, 'Chapter 2: Control']]),
        row(88, 685, [[54, 'ACR']]),
        row(88, 42, [[54, 'Health Level Seven, Version 2.6']]),
      ]),
    ).toBe(54)
  })
})

describe('readAppendixCodeTables', () => {
  // Appendix A's real layout: header at 72/102/139/274/352, a declaring row carrying Type and Name but no
  // number, then rows that each restate their own table number.
  const header = (page: number, y: number) =>
    row(page, y, [
      [72, 'Type'],
      [102, 'Table'],
      [139, 'Name'],
      [274, 'Value'],
      [352, 'Description'],
    ])

  it('reads a table and classifies it from its declaring row', () => {
    const { tables } = readAppendixCodeTables([
      header(1, 710),
      row(1, 700, [
        [72, 'HL7'],
        [139, 'Coding system'],
      ]),
      row(1, 693, [
        [102, '0396'],
        [274, 'ACR'],
        [352, 'American College of Radiology'],
      ]),
      row(1, 676, [
        [102, '0396'],
        [274, 'ART'],
        [352, 'WHO Adverse Reaction Terms'],
      ]),
    ])

    expect(tables.get('0396')).toEqual(['ACR', 'ART'])
  })

  it('drops a user-defined table rather than enforcing values a site chooses', () => {
    const { tables } = readAppendixCodeTables([
      header(1, 710),
      row(1, 700, [
        [72, 'User'],
        [139, 'Hospital Service'],
      ]),
      row(1, 693, [
        [102, '0069'],
        [274, 'SUR'],
        [352, 'Surgery'],
      ]),
    ])

    expect(tables.has('0069')).toBe(false)
  })

  // The appendix carries several registers in this same five-column shape, and one of them is an alphabetical
  // `Type | Table | Name | Section` index. Reading its rows as values is what crossed three tables'
  // classifications; a page with no matching header must contribute nothing at all.
  it('ignores a page whose header is a different register', () => {
    const { tables } = readAppendixCodeTables([
      header(1, 710),
      row(1, 700, [
        [72, 'HL7'],
        [139, 'Coding system'],
      ]),
      row(1, 693, [
        [102, '0396'],
        [274, 'ACR'],
        [352, 'American College of Radiology'],
      ]),
      row(2, 249, [
        [72, 'User'],
        [118, '0295'],
        [161, 'Handicap'],
        [472, '3.4.5.36'],
      ]),
    ])

    expect(tables.get('0396')).toEqual(['ACR'])
    expect(tables.has('0295')).toBe(false)
  })

  // `UNICODE UTF-16` arrives as `UNICODE UTF-` plus a bare `16` on a row carrying no number of its own.
  it('completes a code that broke across two lines', () => {
    const { tables } = readAppendixCodeTables([
      header(1, 710),
      row(1, 700, [
        [72, 'HL7'],
        [139, 'Alternate character sets'],
      ]),
      row(1, 449, [
        [102, '0211'],
        [274, 'UNICODE UTF-'],
        [352, 'UCS Transformation Format, 16-bit form'],
      ]),
      row(1, 438, [[274, '16']]),
    ])

    expect(tables.get('0211')).toEqual(['UNICODE UTF-16'])
  })

  // The dangerous half of the same defect. `UNICODE UTF-` is visibly incomplete, but `ADMINISTRATI` reads as an
  // ordinary code — so a reader keyed on the trailing hyphen shipped thirteen of Table 0391's group names
  // truncated, and every message sending the real code would have been reported. The signal has to be the
  // missing table number, which is what a continuation row lacks.
  it('completes a wrapped code that does not look incomplete', () => {
    const { tables } = readAppendixCodeTables([
      header(1, 710),
      row(1, 700, [
        [72, 'HL7'],
        [139, 'Segment group'],
      ]),
      row(1, 191, [
        [102, '0391'],
        [274, 'ADMINISTRATI'],
      ]),
      row(1, 180, [[274, 'ON']]),
      row(1, 163, [
        [102, '0391'],
        [274, 'ALLERGY'],
        [352, 'Allergy group'],
      ]),
    ])

    expect(tables.get('0391')).toEqual(['ADMINISTRATION', 'ALLERGY'])
  })

  // v2.6's Table 0391 lists `GENERAL RESOURCE` as well as `GENERAL_RESOURCE`, and wraps both: `GENERAL` over
  // `RESOURCE`, and `GENERAL_RESO` over `URCE`. The space is gone from the text layer either way, so what tells
  // them apart is the line left behind — a word too long for the column fills it before breaking, while a break
  // at a space leaves room the next word did not fit into. Joined bare, the first read `GENERALRESOURCE`.
  it('keeps the space where a value wrapped at a word boundary', () => {
    const { tables } = readAppendixCodeTables([
      header(1, 710),
      row(1, 700, [
        [72, 'HL7'],
        [139, 'Segment group'],
      ]),
      row(1, 200, [
        [102, '0391'],
        [274, 'GENERAL'],
        [352, 'General resource group'],
      ]),
      row(1, 189, [[274, 'RESOURCE']]),
      row(1, 172, [
        [102, '0391'],
        [274, 'GENERAL_RESO'],
        [352, 'General resource group'],
      ]),
      row(1, 161, [[274, 'URCE']]),
    ])

    expect(tables.get('0391')).toEqual(['GENERAL RESOURCE', 'GENERAL_RESOURCE'])
  })

  // A word too long for its column does not always fill it to the point: the glyph that failed to fit can be wider
  // than the room it left. `GOAL_OBSERV` stops about one character short of the widest value in v2.6's appendix
  // and still breaks mid-word, which a one-character threshold read as a space — `GOAL_OBSERV ATION`.
  it('joins a mid-word break bare even when its line stops a character short', () => {
    const { tables } = readAppendixCodeTables([
      header(1, 710),
      row(1, 700, [
        [72, 'HL7'],
        [139, 'Segment group'],
      ]),
      row(1, 200, [
        [102, '0391'],
        [274, 'GENERAL_RESO'],
        [352, 'General resource group'],
      ]),
      row(1, 189, [[274, 'URCE']]),
      row(1, 172, [
        [102, '0391'],
        [274, 'GOAL_OBSERV'],
        [352, 'Goal observation group'],
      ]),
      row(1, 161, [[274, 'ATION']]),
    ])

    expect(tables.get('0391')).toEqual(['GENERAL_RESOURCE', 'GOAL_OBSERVATION'])
  })

  // The column's width is the register's, not the page's: a page whose only wrapped value broke at a space has no
  // full-width value of its own to measure the column against, and taking the edge from that page alone would
  // read every such break as mid-word.
  it('measures the column across the register, not only the page a value wrapped on', () => {
    const { tables } = readAppendixCodeTables([
      header(1, 710),
      row(1, 700, [
        [72, 'HL7'],
        [139, 'Segment group'],
      ]),
      row(1, 200, [
        [102, '0391'],
        [274, 'GENERAL_RESO'],
        [352, 'General resource group'],
      ]),
      row(1, 189, [[274, 'URCE']]),
      header(2, 710),
      row(2, 200, [
        [102, '0391'],
        [274, 'PERSONNEL'],
        [352, 'Personnel resource group'],
      ]),
      row(2, 189, [[274, 'RESOURCE']]),
    ])

    expect(tables.get('0391')).toEqual(['GENERAL_RESOURCE', 'PERSONNEL RESOURCE'])
  })

  // A partial table is worse than none: it reports values the standard permits. A value no reading here can
  // take as a code — here a symbol no table is known to list — takes its whole table with it.
  it('refuses a whole table when one of its values cannot be read', () => {
    const { tables, dropped } = readAppendixCodeTables([
      header(1, 710),
      row(1, 700, [
        [72, 'HL7'],
        [139, 'Accept/application acknowledgment conditions'],
      ]),
      row(1, 693, [
        [102, '0155'],
        [274, 'AL'],
        [352, 'Always'],
      ]),
      row(1, 676, [
        [102, '0155'],
        [274, '<'],
        [352, 'Not a value this table states'],
      ]),
    ])

    expect(tables.has('0155')).toBe(false)
    expect(dropped.some((d) => d.owner === 'table 0155')).toBe(true)
  })

  // Table 0505's two codes are both symbols. A symbol is admitted only where `SYMBOL_CODES` says its own table
  // lists it.
  it('admits a symbol the table itself lists', () => {
    const { tables, dropped } = readAppendixCodeTables([
      header(1, 710),
      row(1, 700, [
        [72, 'HL7'],
        [139, 'Cyclic Entry/Exit Indicator'],
      ]),
      row(1, 693, [
        [102, '0505'],
        [274, '#'],
        [352, 'The last service request in a cyclic group.'],
      ]),
      row(1, 676, [
        [102, '0505'],
        [274, '*'],
        [352, 'The first service request in a cyclic group'],
      ]),
    ])

    expect(tables.get('0505')).toEqual(['#', '*'])
    expect(dropped).toEqual([])
  })

  // The admission is per table, never per symbol: HL7 uses `*` as a footnote marker, so admitting it everywhere
  // would ship one as a code in whichever table carries it.
  it('refuses a listed symbol in a table that does not list it', () => {
    const { tables } = readAppendixCodeTables([
      header(1, 710),
      row(1, 700, [
        [72, 'HL7'],
        [139, 'Accept/application acknowledgment conditions'],
      ]),
      row(1, 693, [
        [102, '0155'],
        [274, 'AL'],
        [352, 'Always'],
      ]),
      row(1, 676, [
        [102, '0155'],
        [274, '*'],
        [352, 'A footnote marker, not a code'],
      ]),
    ])

    expect(tables.has('0155')).toBe(false)
  })

  // Table 0301 reserves L, M and N on one row; refusing the row would cost the whole table, and every HD.3 with it.
  it('keeps a row stating several codes for expansion rather than refusing its table', () => {
    const { tables } = readAppendixCodeTables([
      header(1, 710),
      row(1, 700, [
        [72, 'HL7'],
        [139, 'Universal ID type'],
      ]),
      row(1, 693, [
        [102, '0301'],
        [274, 'ISO'],
        [352, 'An International Standards Organization Object'],
      ]),
      row(1, 676, [
        [102, '0301'],
        [274, 'L,M,N'],
        [352, 'These are reserved for locally defined coding'],
      ]),
    ])

    expect(tables.get('0301')).toEqual(['ISO', 'L,M,N'])
  })

  // A user-defined table is never carried, so a value it cannot read refuses nothing, and reporting one would
  // name a table that was never a candidate.
  it('does not report an unreadable value in a table that was never going to be carried', () => {
    const { dropped } = readAppendixCodeTables([
      header(1, 710),
      row(1, 700, [
        [72, 'User'],
        [139, 'Abnormal flags'],
      ]),
      row(1, 693, [
        [102, '0078'],
        [274, 'H'],
        [352, 'Above high normal'],
      ]),
      row(1, 676, [
        [102, '0078'],
        [274, '<'],
        [352, 'Below absolute low-off instrument scale'],
      ]),
    ])

    expect(dropped).toEqual([])
  })

  // The continuation join that completes `ADMINISTRATI` + `ON` also glues a note to the line it wraps onto:
  // v2.6's Table 0119 carries `Note: The new` above a bare `ORC-2-place`, and joined they lose the lower-case
  // word that marks prose, which would refuse the order control codes.
  it('passes over a note even when its wrapped line leaves it reading as one word', () => {
    const { tables } = readAppendixCodeTables([
      header(1, 710),
      row(1, 700, [
        [72, 'HL7'],
        [139, 'Order control codes'],
      ]),
      row(1, 693, [
        [102, '0119'],
        [274, 'NW'],
        [352, 'New order'],
      ]),
      row(1, 676, [
        [102, '0119'],
        [274, 'Note: The new'],
      ]),
      row(1, 665, [[274, 'ORC-2-place']]),
      row(1, 648, [
        [102, '0119'],
        [274, 'CA'],
        [352, 'Cancel order'],
      ]),
    ])

    expect(tables.get('0119')).toEqual(['NW', 'CA'])
  })

  // v2.6 prints Table 0391's segment-group names with no description, and a page can hold nothing else. Such a
  // page cannot show its description column, so it inherits it from the page before — the same register in the
  // same layout — rather than being skipped whole.
  it('reads a page whose rows carry no description, taking the column from the page before', () => {
    const { tables } = readAppendixCodeTables([
      header(1, 710),
      row(1, 700, [
        [72, 'HL7'],
        [139, 'Segment group'],
      ]),
      row(1, 693, [
        [102, '0391'],
        [274, 'ALLERGY'],
        [352, 'Allergy group'],
      ]),
      header(2, 710),
      row(2, 693, [
        [102, '0391'],
        [274, 'CERTIFICATE'],
      ]),
      row(2, 676, [
        [102, '0391'],
        [274, 'CLOCK'],
      ]),
    ])

    expect(tables.get('0391')).toEqual(['ALLERGY', 'CERTIFICATE', 'CLOCK'])
  })

  // But a footnote is the table's own commentary, not a value it failed to read — dropping Table 0119 over the
  // worked example nested in one of its comments would throw away the order control codes.
  it('passes over a footnote without dropping its table', () => {
    const { tables } = readAppendixCodeTables([
      header(1, 710),
      row(1, 700, [
        [72, 'HL7'],
        [139, 'Order control codes'],
      ]),
      row(1, 693, [
        [102, '0119'],
        [274, 'NW'],
        [352, 'New order'],
      ]),
      row(1, 676, [
        [102, '0119'],
        [274, 'In this version of'],
      ]),
      row(1, 659, [
        [102, '0119'],
        [274, 'CA'],
        [352, 'Cancel order'],
      ]),
    ])

    expect(tables.get('0119')).toEqual(['NW', 'CA'])
  })
})

describe('appendixBodyColumns', () => {
  // v2.5.1 heads its columns at 75/107/192/298/421 and lays the rows out at 104/274/352. Trusting the header
  // there put every value left of where the reader looked and yielded nothing for the whole edition.
  it('reads the columns from the body, not from a header that disagrees with it', () => {
    const columns = appendixBodyColumns([
      row(119, 712, [
        [75, 'Type'],
        [107, 'Table'],
        [192, 'Name'],
        [298, 'Value'],
        [421, 'Description'],
      ]),
      row(119, 692, [
        [104, '0391'],
        [274, 'RXDG'],
        [352, 'RXD group'],
      ]),
      row(119, 675, [
        [104, '0391'],
        [274, 'RXEG'],
        [352, 'RXE group'],
      ]),
    ])

    expect(columns).toEqual({ table: 104, value: 274, description: 352 })
  })

  // A page of Table 0391's segment-group names has no description on any row, so the column cannot be read from
  // it. With nothing to fall back on it yields no columns at all, and the page is skipped whole.
  it('takes a column no row on the page shows from the page before', () => {
    const rows = [
      row(123, 692, [
        [102, '0391'],
        [274, 'CERTIFICATE'],
      ]),
      row(123, 675, [
        [102, '0391'],
        [274, 'CLOCK'],
      ]),
    ]

    expect(appendixBodyColumns(rows)).toBeNull()
    expect(appendixBodyColumns(rows, { table: 102, value: 274, description: 352 })).toEqual({
      table: 102,
      value: 274,
      description: 352,
    })
  })
})

describe('expandRanges', () => {
  // Table 0301 writes its three local types on one row. Held as the row, it permits a string nobody sends.
  it('expands a row stating several codes into each of them', () => {
    expect(expandRanges(['ISO', 'L,M,N'])).toEqual({
      codes: ['ISO', 'L', 'M', 'N'],
      patterns: [],
    })
  })

  it('states a citation for every symbol it admits', () => {
    for (const [table, admitted] of SYMBOL_CODES) {
      expect(admitted.why, table).toMatch(/\S/)
      expect(admitted.codes.length, table).toBeGreaterThan(0)
    }
  })

  // Taken literally, `99zzz or L` is a code nobody sends, and every sender of a local coding system — which
  // §2.16.4 explicitly permits — is reported as undefined.
  it('expands a range into the literal and the pattern it stands for', () => {
    expect(expandRanges(['99zzz or L', 'ACR'])).toEqual({
      codes: ['L', 'ACR'],
      patterns: ['^99[A-Za-z0-9]{3}$'],
    })
  })

  it('leaves a table with no range convention exactly as it was', () => {
    expect(expandRanges(['AL', 'ER', 'NE', 'SU'])).toEqual({
      codes: ['AL', 'ER', 'NE', 'SU'],
      patterns: [],
    })
  })

  // A fourth convention would be a new edition saying something new, which is a sourcing pass rather than a
  // default. Shipping it as a literal is the failure mode this refuses.
  it('refuses a table stating a range that has not been sourced', () => {
    expect(expandRanges(['ACR', 'QQzzz'])).toBeNull()
  })

  it('states a citation for every convention it expands', () => {
    for (const [value, convention] of RANGE_CONVENTIONS) {
      expect(convention.why, value).toMatch(/\S/)
      expect(convention.codes.length + convention.patterns.length, value).toBeGreaterThan(0)
    }
  })

  // Independent literals rather than the production patterns, so the expectations cannot drift with them.
  it.each([
    ['99ABC', true],
    ['99zzz', true],
    ['L', true],
    ['ISO639', true],
    ['ISO3166', true],
    ['HL70396', true],
    ['SNOMED', false],
    ['9ABC', false],
    ['ISO12345', false],
  ])('permits %s: %s', (value, expected) => {
    const expanded = expandRanges(['99zzz or L', 'ISOnnnn', 'HL7nnnn'])
    const permits =
      expanded !== null &&
      (expanded.codes.includes(value) || expanded.patterns.some((p) => new RegExp(p).test(value)))
    expect(permits).toBe(expected)
  })
})

describe('value classification', () => {
  it.each([
    ['ACR', true],
    ['UNICODE UTF-8', true],
    ['8859/1', true],
    ['2.A.76.10', false],
  ])('isCode(%s) is %s', (value, expected) => expect(isCode(value)).toBe(expected))

  it.each([
    ['In this version of', true],
    ['Not present', true],
    ['NW or RO', true],
    ['UNICODE UTF-8', false],
    ['KS X 1001', false],
    ['ACR', false],
  ])('readsAsProse(%s) is %s', (value, expected) => expect(readsAsProse(value)).toBe(expected))

  it.each([
    ['[ORC', true],
    ['OBR]', true],
    ['<null>', true],
    ['(2) When the filler', true],
    ['SUGGESTION', true],
    ['...', true],
    ['Note: The newORC-2-place', true],
    ['MDC', false],
  ])('isCommentary(%s) is %s', (value, expected) => expect(isCommentary(value)).toBe(expected))

  // Losing `CE` because the appendix annotates it in its own value cell is not neutral: senders still use it,
  // and every one of them would be reported.
  it.each([
    ['CE (obsolete)', 'CE'],
    ['ACR', 'ACR'],
    ['(2) When the filler', '(2) When the filler'],
  ])('stripAnnotation(%s) is %s', (value, expected) =>
    expect(stripAnnotation(value)).toBe(expected),
  )
})
