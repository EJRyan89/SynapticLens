// Reading the permitted values of HL7's code tables, and the range conventions a few of them state instead of
// listing values.
//
// **Appendix A is the source of record here, not the chapters.** Both renderings exist and the appendix is
// strictly the better one: it repeats its column header on every page, every row restates its own table number,
// its columns sit at fixed x-positions, and it classifies each table HL7-defined or user-defined in a column of
// its own. The chapter rendering has none of those properties, and the one it lacks most is the last: HL7 prints
// with mirrored margins, so a chapter table whose header row does not repeat is silently truncated at a page
// break. That is not hypothetical — it is how Table 0396 shipped as a single value in v2.6 and as 35 of ~200 in
// v2.5.1, ending mid-alphabet at `HOT`, while `design.md` recorded that a partial table is dropped whole. The
// chapter parse is still run, but only to corroborate: see `disagreements`.
//
// ONLY HL7-DEFINED TABLES ARE CARRIED, never user-defined ones: the standard states values for the first and
// leaves the second to the site, so enforcing a user-defined table would report conformant messages. That is the
// same line the `ID`/`IS` data types draw, so the filter and the validator rule's scope are one decision rather
// than two.

import {
  coalesce,
  canonicalHeader,
  columnsOf,
  isPageFurniture,
  joinCells,
  pageMargin,
} from './hl7-table-rows.mjs'

/**
 * How far right of the `Value` column a code may start before the row is not a table row.
 *
 * Measured rather than chosen: a code sits 5pt right of the column in Chapter 2's Table 0008 and 8-10pt in
 * Chapter 7's 0085, while the prose after a table begins ~24pt right and a following section heading ~12pt
 * *left*. 12 separates all three with room on both sides.
 */
const VALUE_COLUMN_SLACK = 12

/**
 * How far a centred code's middle may sit from the middle of the `Value` header above it.
 *
 * Tight on purpose, and tighter than it looks: a centred cell's middle *is* its column's middle by
 * construction, so the only error here is pdfjs' width estimate, which measures under a point across Tables
 * 0104 and 0211. The slack matters because the numbered section heading that *follows* Table 0008 straddles
 * that middle too — `2.14.8.2` spans 90-126 against a header at 102-123 — and misses it by 4.5pt. Widening
 * this to swallow a rounding error would let that heading in as a code, which is the contamination two earlier
 * attempts at this shipped.
 */
const CENTRED_COLUMN_TOLERANCE = 3

/**
 * What Appendix A writes in the value column when a table states no values of its own.
 *
 * `...` marks a user-defined table ("No suggested values defined"). `SUGGESTION` marks an HL7-defined table
 * that defers to an external vocabulary rather than listing codes — Tables 0452, 0453 and 0454 each carry one
 * row reading `SUGGESTION`, described as "ANSI ASC X12 Health Care Provider Taxonomy, Level 1 - Type" and so
 * on. Neither is a code, and a table holding only these is *not claimed* rather than empty, exactly as Table
 * 0399 (Country Code) is when HL7 defers it to ISO 3166. Reading `SUGGESTION` as a value is how three tables
 * came to ship holding one bogus code each.
 */
const DEFER_MARKERS = new Set(['...', 'SUGGESTION'])

/**
 * A value that states a shape rather than a code, recognised by HL7's lower-case placeholder run.
 *
 * Deliberately case-sensitive: HL7 writes its codes in upper case and its placeholders in lower — `99zzz`,
 * `ISOnnnn`, `NNxxx` — so the lower-case run *is* the marker. Table 0070's `XXX` is an ordinary code and stays
 * one precisely because it is upper case.
 *
 * This is the backstop, not the reader: a range it recognises but `RANGE_CONVENTIONS` has not been told about
 * drops its table rather than shipping as a literal.
 */
export const LOOKS_LIKE_A_RANGE = /zzz|nnnn|nnn|xxx/

/**
 * The conventions HL7 writes as a table row in place of its codes, expanded into what they actually permit.
 *
 * Nearly all are ranges; `L,M,N` is a row stating Table 0301's three local types at once, and expands to three
 * literals and no pattern. Its text is no more a code than a range's is, and refused as unreadable it would take
 * the whole table — every `HD`'s universal ID type — with it.
 *
 * **These are the one place this import turns published text into a pattern, so each carries its citation and
 * none is inferred from the shape of the string.** Taken literally they are not codes at all: a sender using
 * the local coding system `99ABC`, which §2.16.4 explicitly permits, would be reported as undefined because the
 * table holds `99zzz or L` and not `99ABC`. Dropping the row instead is no better — it rejects `L` too. So the
 * row is read as the range it says it is.
 *
 * Keyed by the exact cell text, so a row this has not been told about is left alone and reported rather than
 * guessed at: an unsourced range is `unexpandedRanges`, and it drops its table.
 *
 * `0070`'s `XXX` is deliberately absent. It looks like this convention and is not one — Appendix A gives it as
 * "To be specified in another part of the message", an ordinary literal code.
 */
export const RANGE_CONVENTIONS = new Map([
  [
    '99zzz or L',
    {
      codes: ['L'],
      patterns: ['^99[A-Za-z0-9]{3}$'],
      why: 'v2.6 §2.16.4 and Ch07 §7.4.2.6.3: local codes are L (backward compatibility) or 99zzz, z alphanumeric',
    },
  ],
  [
    'ISOnnnn',
    {
      codes: [],
      patterns: ['^ISO\\d{3,4}$'],
      why: 'v2.6 Ch02 Table 0396: "ISO Defined Codes where nnnn is the ISO table number" — nnnn is the number, not a width, and the publishers\' own MSH-19 carries the three-digit ISO639',
    },
  ],
  [
    'HL7nnnn',
    {
      codes: [],
      patterns: ['^HL7\\d{4}$'],
      why: 'v2.6 §2.A.14 (CH02A): "When an HL7 table is used for a CNE data type, the name of coding system component is defined as HL7nnnn where nnnn is the HL7 table number"',
    },
  ],
  [
    'IBTnnnn',
    {
      codes: [],
      patterns: ['^IBT\\d{1,4}$'],
      why: 'v2.6 Ch02 Table 0396: "ISBT 128 codes where nnnn specifies a specific table within ISBT 128"',
    },
  ],
  [
    'X12DEnnnn',
    {
      codes: [],
      patterns: ['^X12DE\\d{1,4}$'],
      why: 'v2.6 Ch02 Table 0396: "Code list associated with X12 Data Element nnnn. Example: X12DE738"',
    },
  ],
  [
    'NCPDPnnnnsss',
    {
      codes: [],
      patterns: ['^NCPDP\\d{1,4}[A-Za-z]{0,3}$'],
      why: 'v2.6 Appendix A Table 0396: "NCPDP code list for data element nnnn [as used in segment sss]" — the bracketed segment suffix is optional, which is what the brackets mark',
    },
  ],
  [
    'NNxxx',
    {
      codes: [],
      patterns: ['^NN[A-Za-z]{3}$'],
      why: 'v2.6 §2.A Table 0203: "National Person Identifier where the xxx is the ISO 3166 3-character (alphabetic) country code"',
    },
  ],
  [
    'L,M,N',
    {
      codes: ['L', 'M', 'N'],
      patterns: [],
      why: 'v2.6 Appendix A Table 0301 (§2.A.33.3): one row reading "These are reserved for locally defined coding schemes" — three codes written together, not one code containing commas',
    },
  ],
])

/**
 * The symbols a table lists as codes, keyed by the table that lists them.
 *
 * **Keyed by table, never admitted by shape**: the same characters are HL7's typography elsewhere — `*` marks a
 * footnote — so widening `isCode` instead would ship one as a code in whichever table carries it. A symbol read in
 * any other table still takes its table with it, and one named here is still only carried where the source prints
 * it. User-defined tables are absent because they are never carried.
 */
export const SYMBOL_CODES = new Map([
  [
    '0505',
    {
      codes: ['#', '*'],
      why: 'v2.6 §4.5.5.7 Table 0505: "#" is the last service request in a cyclic group and "*" the first',
    },
  ],
  [
    '0523',
    {
      codes: ['%'],
      why: 'v2.6 §2.A.19.3 Table 0523: "%" indicates a percent change, beside "a" for an absolute one',
    },
  ],
])

/**
 * Whether a value `isCode` would refuse is one this import has been told to keep: a row HL7 writes in place of
 * its codes, or a symbol its own table lists.
 *
 * One predicate for both readers, because the chapter reading only corroborates the appendix if the two admit the
 * same things — and in the chapter reader an unadmitted value ends the table, so a difference there truncates.
 */
function isAdmitted(table, value) {
  return RANGE_CONVENTIONS.has(value) || (SYMBOL_CODES.get(table)?.codes.includes(value) ?? false)
}

/**
 * Whether a cell in the `Value` column holds a code.
 *
 * Spaces and slashes are inside real codes, not signs of prose: Table 0211 lists `UNICODE UTF-8` and `8859/1`.
 * Rejecting them dropped exactly those, and the reference corpus reported four `MSH-18` values that are in the
 * standard's own table. The column test is what keeps prose out, so this only has to describe a code's shape.
 *
 * The one exception is a **section number**, which lands in the value column in two forms: a chapter heading
 * carried whole, as Chapter 9's `9.9.4.11 CON-11`, and a bare cross-reference into Chapter 2A, as `2.A.76.10`
 * at the end of Table 0472. Both are rejected here rather than by position, and for the heading that rejection
 * is also what ends the table. Table 0104's values are dotted numbers too (`2.3.1`), so what is excluded is the
 * number *followed by a heading* and the appendix form no code shares — never a dotted number by itself.
 */
export function isCode(value) {
  return (
    /^[A-Za-z0-9][A-Za-z0-9 ._/+-]{0,29}$/.test(value) &&
    !/^\d+(\.\d+)+\s/.test(value) &&
    !/^\d+\.[A-Z]\.\d/.test(value)
  )
}

/**
 * Whether a multi-word value is a sentence rather than a code.
 *
 * Appendix A lays a table's explanatory notes out on rows that carry a table number and begin in the value
 * column, so neither the number nor the position separates them — "In this version of HL7, ..." sits under
 * Table 0119 exactly where its codes sit. What does separate them is case: HL7 writes its codes in upper case,
 * and every multi-word code in either edition holds up — `UNICODE UTF-8`, `CNS 11643-1992`, `ISO IR159`,
 * `KS X 1001`, `8H SHIFT`, `ISO 2022-1994`. The notes all carry an entirely lower-case word, which is what this
 * asks about: `In this version of`, `The replacement`, `An Identifier for a`, `Not present`, `NW or RO`.
 *
 * Single-word values are never judged here — a one-word code is not a sentence, and `isCode` already bounds it.
 * The range conventions are taken out before this is reached, which is why `99zzz or L` does not trip it.
 */
export function readsAsProse(value) {
  const words = value.split(/\s+/)
  return words.length > 1 && words.some((word) => /^[a-z]+$/.test(word))
}

/**
 * A code with HL7's inline status note taken off it: `CE (obsolete)` is the code `CE`.
 *
 * The appendix annotates a deprecated code in its own value cell rather than in a column of its own, so the
 * note has to come off or the code is lost — and losing it is not neutral: Table 0396 would then lack `CE`
 * while senders still use it, and every one of them would be reported. Only a *trailing* parenthesis is taken,
 * and only when what remains is itself a code, so a row that merely opens with an aside is left alone for
 * `isCommentary` to reject.
 */
export function stripAnnotation(value) {
  const bare = value.replace(/\s*\([^()]*\)\s*$/, '').trim()
  return bare.length > 0 && bare !== value && isCode(bare) ? bare : value
}

/**
 * Whether a value the readers could not take as a code is the table's own commentary rather than a code they
 * failed to read.
 *
 * **The distinction decides whether a table is dropped**, so it is the most consequential test here: a table
 * carrying a value nobody could read is partial, and a partial table reports codes the standard permits. But
 * HL7 lays commentary inside its tables, so dropping one over its own footnote throws away real codes.
 *
 * Four shapes are commentary, and nothing else is:
 *   - prose, which `readsAsProse` decides by case;
 *   - a note, which HL7 opens with `Note:` — case alone misses one the continuation join has glued to its
 *     wrapped line, since `Note: The new` + `ORC-2-place` leaves no lower-case word to mark prose;
 *   - a worked-example fragment, which HL7 writes with segment brackets — no HL7 code contains a bracket;
 *   - HL7's own notations for "nothing here": a bracketed `<null>`, and a parenthesised aside opening a row.
 *
 * Everything else that failed to read is a real code this cannot handle, and takes its table with it.
 */
export function isCommentary(value) {
  return (
    DEFER_MARKERS.has(value) ||
    readsAsProse(value) ||
    /^Note:/i.test(value) ||
    /[[\]]/.test(value) ||
    /^<null>$/i.test(value) ||
    /^\(/.test(value)
  )
}

/**
 * Where the `Value` column sits and where it stops, read from the header row, or null where it has no bound.
 *
 * The span rather than the left edge, because the two alignments need different tests: a left-aligned column is
 * recognised by its cells starting at the header's x, a centred one by its cells straddling the header's middle.
 *
 * The bound is the **next header label along, whatever it is called**, and it has to be: Table 0354 is headed
 * `Value | Events | Comment`, so bounding the values at the nearest column this import names by hand put the
 * events inside them and read `ACK Varies` for `ACK`.
 */
function valueColumn(row) {
  const groups = coalesce(row.cells)
  const at = groups.findIndex((group) => canonicalHeader(group.text) === 'VALUE')
  const next = at < 0 ? undefined : groups[at + 1]
  return next === undefined ? null : { x: groups[at].x, end: groups[at].end, bound: next.x }
}

/**
 * A column span moved by the difference between two pages' left margins.
 *
 * The correction the chapter reader needs at a page break and had no way to make. Only the offset changes; the
 * column's width and its distance from the next column are properties of the table, not of the page.
 */
function shifted(column, by) {
  return { x: column.x + by, end: column.end + by, bound: column.bound + by }
}

/**
 * The permitted values of every HL7-defined code table in one chapter.
 *
 * **Which column a cell sits in is what the row is** — do not reduce this to reading text, and do not end the
 * table at the first row without a value. Both were tried and both truncate silently.
 *
 * A code is decided by the column, and the end of the table by where a row that is *not* one begins:
 *   - a row inside the `Value` column that stops short of `Description` is a code;
 *   - a row beginning at or right of `Description` is inside the table's body — a wrapped cell, or a worked
 *     example nested in a comment — and is passed over;
 *   - anything else has escaped the table's left edge, so the table has ended.
 *
 * **The left edge moves at a page break**, because HL7 mirrors its margins, so columns are shifted by the
 * difference between the two pages' margins whenever a table crosses one. Reading that shift as the table
 * ending truncates it to a single value, and a table whose header repeats will re-anchor and hide the bug.
 */
export function readChapterCodeTables(rows) {
  const margins = new Map()
  for (const row of rows) {
    if (!margins.has(row.page)) {
      margins.set(row.page, pageMargin(rows.filter((r) => r.page === row.page)))
    }
  }

  const tables = new Map()
  const dropped = []
  let table = null
  let column = null
  let page = null

  for (const row of rows) {
    if (isPageFurniture(row.text)) continue

    // A live table crossing into a new page brings its columns with it, corrected for that page's margin.
    if (page !== row.page) {
      const from = margins.get(page)
      const to = margins.get(row.page)
      if (column !== null && from != null && to != null) column = shifted(column, to - from)
      page = row.page
    }

    const heading = /^(HL7|User-defined|Externally defined)\s*Table\s*0*(\d{1,4})\s*[-–]/i.exec(
      row.text,
    )
    if (heading) {
      // A heading closes whatever preceded it, whether or not this one is a table worth reading.
      table = /^HL7$/i.test(heading[1]) ? heading[2].padStart(4, '0') : null
      column = null
      continue
    }

    if (table === null) continue

    // The header repeats on most pages a table spans, so it is re-read rather than assumed to carry across.
    // Table 0396 is the one that does not, which is why the margin correction above cannot be left out.
    if (columnsOf(row, ['VALUE'], []) !== null) {
      const read = valueColumn(row)
      if (read === null) {
        dropped.push({
          owner: `table ${table}`,
          seq: 0,
          name: row.text.slice(0, 40),
          why: 'no column bounds the values',
        })
      }

      column = read
      continue
    }

    if (column === null) continue

    const valueCells = row.cells.filter((cell) => cell.x < column.bound - 2)
    const span =
      valueCells.length === 0
        ? null
        : { x: valueCells[0].x, end: valueCells[valueCells.length - 1].end }
    const middle = (column.x + column.end) / 2
    const inColumn =
      span !== null &&
      span.end <= column.bound - 2 &&
      ((span.x >= column.x - 2 && span.x <= column.x + VALUE_COLUMN_SLACK) ||
        Math.abs((span.x + span.end) / 2 - middle) <= CENTRED_COLUMN_TOLERANCE)

    const value = inColumn ? joinCells(valueCells).trim() : ''
    if (inColumn && (isCode(value) || isAdmitted(table, value))) {
      // A value that broke across lines is half a code, and the other half reads as a second one — Table 0356's
      // `ISO 2022-1994` came out as `ISO 2022-` and `1994`. Both would be enforced, and a message carrying the
      // real value reported. The half ending in the hyphen is the detectable part, and the table goes with it.
      if (value.endsWith('-')) {
        dropped.push({
          owner: `table ${table}`,
          seq: 0,
          name: value,
          why: 'a value broke across lines',
        })
        tables.delete(table)
        table = null
        column = null
        continue
      }

      if (!tables.has(table)) tables.set(table, [])
      if (!tables.get(table).includes(value)) tables.get(table).push(value)
      continue
    }

    if (inColumn) {
      dropped.push({ owner: `table ${table}`, seq: 0, name: value.slice(0, 40), why: 'not a code' })
    }

    // Inside the table's body, so read on; left of it, so the table has ended.
    if (row.cells[0].x < column.bound - 4) {
      table = null
      column = null
    }
  }

  return { tables, dropped }
}

/**
 * The column x-positions Appendix A's consolidated table declares, or null where the row is not its header.
 *
 * Five columns — `Type | Table | Name | Value | Description` — and all five are required, because the whole
 * reason to prefer this rendering is that it is uniform. A page whose header reads differently is a page this
 * has misunderstood, and reading it anyway is how a consolidated index turns into confident nonsense.
 */
function appendixColumns(row) {
  const groups = coalesce(row.cells)
  const at = new Map()
  for (const group of groups) {
    const name = canonicalHeader(group.text)
    if (['TYPE', 'TABLE', 'NAME', 'VALUE', 'DESCRIPTION'].includes(name) && !at.has(name)) {
      at.set(name, group.x)
    }
  }

  return at.size === 5 ? at : null
}

/** The commonest value in a list, which reads a column's position from the rows that actually sit in it. */
function mode(values) {
  const counts = new Map()
  for (const value of values) counts.set(value, (counts.get(value) ?? 0) + 1)
  let best = null
  for (const [value, count] of counts) {
    if (best === null || count > best.count) best = { value, count }
  }

  return best?.value ?? null
}

/**
 * Where a page's table-number, value and description columns actually sit, or null where it has no value rows.
 *
 * **Read from the body rather than from the header, because the two disagree.** v2.5.1's appendix heads its
 * columns at x=75/107/192/298/421 and then lays the rows out at 104/274/352 — the header is centred over a
 * column its cells start well left of. Trusting the header there put every value left of where the reader was
 * looking and yielded nothing at all for the whole edition, while v2.6 happened to agree closely enough to work.
 * The header still decides *whether* a page is one of these tables; only the positions come from the body.
 *
 * The commonest position rather than the first, so one ragged row cannot move a column.
 *
 * **A column no row on the page shows is taken from `previous`**, the columns of the page before in the same
 * register. It is the description that goes missing — a table whose values carry none, such as v2.6's segment
 * groups in Table 0391, can fill a page — and answering null skips that page whole, leaving its table partial.
 * The positions belong to the register rather than the page, since Appendix A does not mirror its margins the way
 * the chapters do, so carrying a column across a break is safe where carrying a *header* across one is not.
 */
export function appendixBodyColumns(rows, previous = null) {
  const numbered = []
  for (const row of rows) {
    const at = row.cells.findIndex((cell) => /^\d{1,4}$/.test(cell.text))
    if (at >= 0 && row.cells.length > at + 1) numbered.push({ row, at })
  }

  if (numbered.length === 0) return null

  const table = mode(numbered.map(({ row, at }) => row.cells[at].x))
  const rest = numbered.filter(({ row, at }) => row.cells[at].x === table)
  const value = mode(rest.map(({ row, at }) => row.cells[at + 1]?.x).filter((x) => x !== undefined))
  const description =
    mode(rest.map(({ row, at }) => row.cells[at + 2]?.x).filter((x) => x !== undefined)) ??
    previous?.description ??
    null

  return table === null || value === null || description === null
    ? null
    : { table, value, description }
}

/**
 * How far the widest value that stays inside its column reaches from the column's start, across a register.
 *
 * This is the column's usable width, which a wrapped value is measured against to tell a break at a space from a
 * word that was too long to fit. **Taken over the whole register rather than one page**, because a page can hold
 * nothing but short values and a break at a space, and its own widest value would then be that short line.
 * Positions differ by page, which is why each width is taken from its own page's column start. A cell running
 * past the description column is left out, since that is a note overrunning rather than a value fitting.
 */
function widestValue(register) {
  let widest = 0
  for (const { pageRows, body } of register) {
    for (const row of pageRows) {
      for (const cell of row.cells) {
        if (cell.x >= body.value - 3 && cell.end <= body.description - 3) {
          widest = Math.max(widest, cell.end - body.value)
        }
      }
    }
  }

  return widest
}

/**
 * Every HL7-defined code table's values, read from Appendix A's consolidated Data Definition Tables.
 *
 * **Each row restates its own table number**, so nothing here depends on remembering which table is open and a
 * page break cannot truncate anything. That is the whole reason this rendering is preferred to the chapters'.
 *
 * **Read a page at a time, and only a page whose header says it is one of these tables.** The appendix carries
 * several registers in the same five-column shape — an alphabetical `Type | Table | Name | Section` index among
 * them — and letting a header carry across a break reads that index's rows as values. The same trap
 * `segmentIndex` documents for §A.3 and §A.4, in the same appendix.
 *
 * The one thing a row does *not* restate is the classification. `Type` and `Name` sit alone on a row carrying
 * neither number nor value — `HL7 | Coding system`, with `0396` beginning below — so it is held pending and
 * attaches to the next table number seen. It survives a page break deliberately, since a declaring row can be
 * the last line on its page. A table whose declaring row was never read stays unclassified and is dropped
 * rather than assumed HL7-defined, which is the direction that cannot report a conformant message.
 */
export function readAppendixCodeTables(rows) {
  const tables = new Map()
  const kinds = new Map()
  // Each table a value could not be read in, with the reasons — reported once the table is classified.
  const broken = new Map()
  const dropped = []
  let pendingKind = null
  let current

  const pages = new Map()
  for (const row of rows) {
    if (!pages.has(row.page)) pages.set(row.page, [])
    pages.get(row.page).push(row)
  }

  // Every page of this register, with its columns. A page whose rows cannot show one of them takes it from the
  // page before, as `appendixBodyColumns` explains.
  const register = []
  let previous = null
  for (const pageRows of pages.values()) {
    const body = pageRows.some((row) => appendixColumns(row) !== null)
      ? appendixBodyColumns(pageRows, previous)
      : null
    if (body === null) continue
    previous = body
    register.push({ pageRows, body })
  }

  const valueWidth = widestValue(register)

  for (const { pageRows, body } of register) {
    /** The cells of a row that sit in the value column. */
    const valueCellsOf = (row) =>
      row.cells.filter((cell) => cell.x >= body.value - 3 && cell.x < body.description - 3)

    // A cell belongs to a column only if it starts in it and **stops short of the next one**. Position alone is
    // not enough: the appendix lays a table's footnotes out on numbered rows, so Table 0119's "In this version
    // of HL7, ..." begins exactly where its codes begin. What separates them is that the note runs on through
    // the description column and a code never does.
    const valueOf = (row) => {
      const within = valueCellsOf(row)
      if (within.length === 0) return ''

      const text = joinCells(within).trim()

      // Overrunning the description column is how a footnote gives itself away — the note runs on and a code
      // does not. **But a long code overruns too**, and rejecting on width alone silently lost thirteen of
      // Table 0391's segment-group names (`ASSOCIATED_RX_ADMIN`, `AUTHORIZATION`), which is precisely the
      // partial table this reader exists to refuse. What separates them is the space: HL7's codes carry none,
      // and every note is a sentence. So width rejects only what also reads as several words.
      if (within[within.length - 1].end > body.description - 3 && /\s/.test(text)) return ''

      return text
    }

    /** Whether a row states no table number of its own, and so can only continue the row above. */
    const isContinuation = (row) => {
      const number = row.cells.find((cell) => Math.abs(cell.x - body.table) < 3)
      return number === undefined || !/^\d{1,4}$/.test(number.text)
    }

    for (let index = 0; index < pageRows.length; index += 1) {
      const row = pageRows[index]
      if (isPageFurniture(row.text) || appendixColumns(row) !== null) continue

      // A declaring row is recognised by its own first cell rather than by column arithmetic, which is what
      // makes it work in both editions despite their headers sitting in different places.
      const first = row.cells[0]?.text ?? ''
      if (/^(HL7|User|Externally\s*defined)$/i.test(first)) {
        pendingKind = /^HL7$/i.test(first) ? 'HL7' : 'OTHER'
        continue
      }

      const numberCell = row.cells.find((cell) => Math.abs(cell.x - body.table) < 3)
      if (numberCell !== undefined && /^\d{1,4}$/.test(numberCell.text)) {
        current = numberCell.text.padStart(4, '0')
        if (pendingKind !== null && !kinds.has(current)) {
          kinds.set(current, pendingKind)
          pendingKind = null
        }
      } else {
        // A row with no number of its own is a wrapped cell, and is read only as a continuation, below.
        continue
      }

      let value = valueOf(row)
      if (value.length === 0) continue

      // **A code that broke across lines is completed from the rows below.** The appendix wraps a long value
      // inside its own column and leaves the rest on rows carrying no table number: `UNICODE UTF-16` arrives as
      // `UNICODE UTF-` then a bare `16`, and `ADMINISTRATION` as `ADMINISTRATI` then `ON`.
      //
      // **The signal is the missing table number, not a trailing hyphen.** Only the hyphenated half is visibly
      // incomplete; `ADMINISTRATI` looks like an ordinary code, which is how Table 0391 came to carry thirteen
      // truncated ones — worse than dropping them, because a message sending the real code gets reported. A row
      // that states no number of its own cannot be a value in its own right, so it can only be a continuation.
      //
      // **Whether the join takes a space is read from the line the value left.** The text layer carries no
      // space at a line break either way, and the table holds both kinds: v2.6's Table 0391 lists
      // `GENERAL RESOURCE` beside `GENERAL_RESOURCE`, wrapped as `GENERAL` over `RESOURCE` and as `GENERAL_RESO`
      // over `URCE`. A word too long for its column fills the line before it breaks; a break at a space leaves
      // room that the next word did not fit into. So the join is spaced when the line above had room for **two**
      // more characters of what follows — measured against the widest value the register keeps inside the
      // column — and bare otherwise. Two rather than one because the glyph that failed to fit can be wider than
      // an average one: `GOAL_OBSERV` stops a character short and still broke mid-word. Measured on v2.6, every
      // mid-word break leaves under one character of room and every break at a space three or more, so two sits
      // in the gap rather than at either edge. A value ending in a hyphen broke *after* it, and takes no space.
      // A note wraps the same way — Table 0119's "In this version of" continues "HL7, r" — and joining leaves it
      // prose, which `isCommentary` still refuses.
      for (
        let ahead = index + 1;
        ahead < pageRows.length && isContinuation(pageRows[ahead]);
        ahead += 1
      ) {
        const rest = valueOf(pageRows[ahead])
        if (rest.length === 0) break
        const above = valueCellsOf(pageRows[ahead - 1])
        const first = valueCellsOf(pageRows[ahead])[0]
        const room = body.value + valueWidth - above[above.length - 1].end
        const character = (first.end - first.x) / first.text.length
        value += !value.endsWith('-') && room >= 2 * character ? ` ${rest}` : rest
      }

      // A range convention is not a literal code and is left as written; `expandRanges` reads it later. A symbol
      // the table itself lists is the code it looks like.
      const code = isAdmitted(current, value) ? value : stripAnnotation(value)
      if (isAdmitted(current, code)) {
        if (!tables.has(current)) tables.set(current, [])
        if (!tables.get(current).includes(code)) tables.get(current).push(code)
        continue
      }

      // The table's own footnotes and worked examples say nothing about its values, so they are passed over and
      // the table stays whole.
      if (isCommentary(code)) continue

      // Everything else that is not a code is a code this could not read — a symbol its table is not known to
      // list, an empty cell, a placeholder like `Q<integer>D`, or half of a wrapped value.
      // **Its table is partial, and a partial table reports values the standard permits**, so the table is
      // refused rather than shipped short. The reason is held until the table is classified, below.
      if (!isCode(code) || code.endsWith('-')) {
        if (!broken.has(current)) broken.set(current, [])
        broken.get(current).push({
          owner: `table ${current}`,
          seq: 0,
          name: code.slice(0, 40),
          why: code.endsWith('-')
            ? 'a value broke across lines'
            : 'a value this cannot read as a code',
        })
        continue
      }

      if (!tables.has(current)) tables.set(current, [])
      if (!tables.get(current).includes(code)) tables.get(current).push(code)
    }
  }

  // A refusal is reported only for a table that could have been carried: a user-defined one never is, however
  // well it reads, and naming it would list a table that was never a candidate.
  for (const [table, reasons] of broken) {
    if (kinds.get(table) !== 'OTHER') dropped.push(...reasons)
  }

  // Only HL7-defined tables survive; an unclassified or partially-read one is dropped rather than assumed.
  const hl7 = new Map()
  for (const [table, values] of tables) {
    if (broken.has(table)) continue
    const kind = kinds.get(table)
    if (kind === 'HL7') {
      hl7.set(table, values)
    } else if (kind === undefined) {
      dropped.push({
        owner: `table ${table}`,
        seq: 0,
        name: '',
        why: 'Appendix A never classified it HL7-defined or user-defined',
      })
    }
  }

  return { tables: hl7, dropped }
}

/**
 * A table's values with any range convention expanded, or null where one is stated that has not been sourced.
 *
 * Null is the important half: an unrecognised range would otherwise ship as a literal and report every value it
 * was meant to permit. `RANGE_CONVENTIONS` names every convention the two editions state, so another is a new
 * edition saying something new — which is a sourcing pass, not a default.
 */
export function expandRanges(values) {
  const codes = []
  const patterns = []
  for (const value of values) {
    const range = RANGE_CONVENTIONS.get(value)
    if (range !== undefined) {
      codes.push(...range.codes)
      patterns.push(...range.patterns)
      continue
    }

    // A value nothing has sourced but that looks like a range is refused rather than shipped as a literal.
    if (LOOKS_LIKE_A_RANGE.test(value)) return null
    codes.push(value)
  }

  return { codes, patterns }
}

/**
 * Tables the two renderings do not agree on, as `{ table, only }` naming which side holds what.
 *
 * Reported rather than acted on. Appendix A is the source of record, so a disagreement does not drop a table —
 * it says the chapter parse lost something (the truncation this exists to catch) or found something the
 * appendix omits, and both are worth a reader's attention in the provenance file. Chapter values that are a
 * *prefix* of an appendix value are not disagreements: the chapter tables wrap a long cell across two lines and
 * the appendix does not, which is how v2.5.1's Table 0396 read `99zzz or` and `L` as two values.
 */
export function disagreements(chapter, appendix) {
  const out = []
  for (const [table, appendixValues] of appendix) {
    const chapterValues = chapter.get(table)
    if (chapterValues === undefined) continue

    const missing = appendixValues.filter((v) => !chapterValues.includes(v))
    const extra = chapterValues.filter(
      (v) => !appendixValues.includes(v) && !appendixValues.some((a) => a.startsWith(v)),
    )

    if (missing.length > 0 || extra.length > 0) {
      out.push({ table, missingFromChapter: missing.length, notInAppendix: extra })
    }
  }

  return out
}
