// Turning a pdfjs text layer into rows of positioned cells, shared by every table the HL7 import reads:
// segment attribute tables, data-type component tables, message structures and code tables.
//
// **Positions rather than text, and do not change it:** a flat rendering cannot be parsed reliably, because
// `RP/#` and `TBL#` are optional and adjacent so "O  0001" and "O Y  " collapse to the same whitespace run.
// pdfjs exposes each item's x/y and every table restates its column header, so cells are assigned by
// coordinate and an empty cell is an absent item rather than an ambiguous gap.
//
// These live here rather than in the script so they can be unit-tested against synthetic rows — the only way
// to reproduce a page layout without the licensed PDFs, which HL7's no-cost licence forbids redistributing, so
// no fixture may be cut from the source. See the HL7 row in `standards/README.md`.

/**
 * Rows on a page, grouped by their vertical position.
 *
 * A tolerance is needed because a row's items are not always emitted at exactly the same y — superscripts and
 * differing font sizes shift by a point or two. 2.5pt is under the ~12pt line spacing these tables use, so it
 * cannot merge adjacent rows.
 *
 * **Each row carries the page it came from**, because column positions are only valid on the page whose header
 * stated them: HL7 prints with mirrored margins, so the body shifts at every page break. A reader that
 * concatenates pages and forgets the boundary silently truncates tables — see `readChapterCodeTables`.
 */
export function rowsOf(textContent, page) {
  const rows = []
  for (const item of textContent.items) {
    if (!item.str.trim()) continue
    const x = item.transform[4]
    const y = item.transform[5]
    let row = rows.find((r) => Math.abs(r.y - y) <= 2.5)
    if (!row) {
      row = { y, page, cells: [] }
      rows.push(row)
    }
    row.cells.push({ x, end: x + (item.width ?? 0), text: item.str.trim() })
  }

  for (const row of rows) {
    row.cells.sort((a, b) => a.x - b.x)
    row.text = joinCells(row.cells)
  }

  return rows.sort((a, b) => b.y - a.y)
}

/**
 * Cells joined into text, inserting a space only where the source actually had one.
 *
 * pdfjs splits a run of text at font and kerning boundaries, so a single word arrives as several items — always
 * joining with a space renders "Message Control ID" as "Message Cont rol ID", which then reads as two different
 * element names sharing one ITEM#. The gap between one item's end and the next one's start says which it is;
 * 1.2pt is comfortably below an inter-word space at these sizes and above intra-word kerning.
 */
export function joinCells(cells) {
  let out = ''
  let prevEnd = null
  for (const cell of cells) {
    if (prevEnd !== null) out += cell.x - prevEnd > 1.2 ? ' ' : ''
    out += cell.text
    prevEnd = cell.end
  }

  return out
}

/**
 * Adjacent cells merged into the words they came from.
 *
 * pdfjs splits at kerning boundaries with no regard for word edges, and the *headers* suffer worst: `ELEMENT
 * NAME` arrives as `ELEMEN` + `T NAME`. Matching per cell therefore missed those tables entirely.
 */
export function coalesce(cells) {
  const groups = []
  for (const cell of cells) {
    const last = groups[groups.length - 1]
    if (last && cell.x - last.end <= 1.2) {
      last.text += cell.text
      last.end = cell.end
    } else {
      groups.push({ x: cell.x, end: cell.end, text: cell.text })
    }
  }

  return groups
}

/**
 * A header label reduced to its canonical key: `ITEM#`, `ITEM` and `I TEM #` are all `ITEM`.
 *
 * `R/O` is Chapter 14's spelling of the optionality column, which every other chapter heads `OPT`. Treating
 * them as different columns cost that chapter's segments entirely.
 */
export function canonicalHeader(text) {
  const key = text.replace(/\s+/g, '').replace(/#/g, '').toUpperCase()
  // The optionality column is headed `OPT` in most chapters, `R/O` in Chapter 14, and `R/O/C` in the later
  // Chapter 17 tables — three spellings of one column, each of which cost whole chapters when unrecognised.
  return /^R(\/[OC]){1,2}$/.test(key) ? 'OPT' : key
}

/**
 * The column x-positions a table header declares, or null where the row is not one.
 *
 * Read per table rather than assumed globally: the chapters do not share one layout, and a hard-coded set of
 * x-positions would silently mis-assign cells in whichever chapter differs.
 */
export function columnsOf(row, required, optional) {
  const groups = coalesce(row.cells)
  const wanted = [...required, ...optional]
  const found = new Map()

  // A header label can arrive as several groups, and the gap between them is not reliably narrower than the
  // gap between columns: `ELEMENT` and `NAME` sit 3pt apart in Chapter 2's narrow tables, while `ITEM` and its
  // `#` may be on different lines entirely. So runs of up to three consecutive groups are tried, longest
  // first, and the column is anchored at the first of them. Coalescing harder instead would merge genuinely
  // separate columns in the wide tables.
  for (let start = 0; start < groups.length; start += 1) {
    for (let take = Math.min(3, groups.length - start); take >= 1; take -= 1) {
      const name = canonicalHeader(
        groups
          .slice(start, start + take)
          .map((g) => g.text)
          .join(''),
      )
      if (wanted.includes(name) && !found.has(name)) {
        found.set(name, groups[start].x)
        break
      }
    }
  }

  // Required columns only, and `#` ignored throughout. `RP/#` and `TBL#` are absent from the narrower tables,
  // and several headers wrap so that `ITEM` sits on one line with its `#` on the next — demanding the literal
  // eight found 95 segments where the standard defines ~135.
  return required.every((name) => found.has(name)) ? found : null
}

/** Running heads, footers and the copyright line, which sit in the text stream between a table's rows. */
export function isPageFurniture(text) {
  return (
    /Health\s*Level\s*Seven/i.test(text) ||
    /All\s*rights\s*reserved/i.test(text) ||
    /Final\s*Standard/i.test(text) ||
    /^Page\s+\d+-\d+/i.test(text) ||
    /^(January|February|March|April|May|June|July|August|September|October|November|December)\s+\d{4}/i.test(
      text,
    ) ||
    /^Chapter\s+\d+:/i.test(text)
  )
}

/**
 * The left margin of one page's body, or null where the page has no body rows.
 *
 * **HL7 prints with mirrored margins**, so the same table's rows begin ~36pt further left on a verso page than
 * on the recto before it. Measured on v2.6 Chapter 2: Table 0396's `Value` column is at x=90 on page 87 and its
 * continuation is at x=54 on page 88. Nothing about the rows themselves says so, which is why the shift has to
 * be measured per page and applied when a table crosses the break.
 *
 * The minimum start rather than the commonest, because the body's left edge *is* the minimum: the running head
 * and footer sit on the same margin, and a cell can only start right of it. Furniture is excluded anyway, since
 * the running head is right-aligned on recto pages and would read as a margin 380pt in.
 */
export function pageMargin(rows) {
  let margin = null
  for (const row of rows) {
    if (row.cells.length === 0 || isPageFurniture(row.text)) continue
    const x = row.cells[0].x
    if (margin === null || x < margin) margin = x
  }

  return margin
}
