// Converts an HL7 standard edition's published tables into the JSON Lines resources the validator embeds:
// per-segment field definitions and per-data-type component definitions. Which edition is read is decided by
// the chapter filenames, never by an argument — see editionOf.
//
// Usage:  node scripts/import-hl7-tables.mjs "<directory holding V251_*.pdf or V26_*.pdf>"
//
// The source is NOT in this repository and must not be: HL7's no-cost licence forbids redistribution, and
// permits building products that implement "but do not directly incorporate" the material. See the HL7 row in
// standards/README.md, which is the authoritative statement. Supply your own licensed copy's directory.
//
// WHAT IS DELIBERATELY NOT WRITTEN: the Appendix A segment index and each row's ITEM# are read, used and
// dropped. An attribute earns a place in the output by having a rule that reads it; "might be useful later" is
// reproduction with no implementation to justify it.
//
// WHY A LIBRARY HERE, when import-mdc-terms.mjs hand-parses its .xlsx: PDF text extraction is font-encoding
// and CMap work where an .xlsx is a zip of XML. pdfjs-dist is Apache-2.0 with *no dependencies of its own*,
// which is what the hand-parse elsewhere is avoiding.
//
// Rows come from `lib/hl7-table-rows.mjs`, which reads cell *positions* rather than text; that file states why
// and it is not a detail to change casually.

import { createHash } from 'node:crypto'
import { readFileSync, readdirSync, writeFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { getDocument } from 'pdfjs-dist/legacy/build/pdf.mjs'
import { columnsOf, isPageFurniture, joinCells, rowsOf } from './lib/hl7-table-rows.mjs'
import {
  LOOKS_LIKE_A_RANGE,
  disagreements,
  expandRanges,
  readAppendixCodeTables,
  readChapterCodeTables,
} from './lib/hl7-code-tables.mjs'

const OUT_DIR = resolve(
  fileURLToPath(new URL('.', import.meta.url)),
  '../../src/SynapticLens.Hl7.Core/Resources',
)
/**
 * The editions this script knows how to read, keyed by the filename prefix each one's chapters carry.
 *
 * `floors` are the *minimum* counts an import must reach. They exist to catch collapse — a wrong column key
 * once turned every table into nothing and the run still exited 0 — not to pin an exact count, which is the
 * resource-sanity test's job against the committed artefact. So they sit comfortably below the real figures
 * (both editions land on 77 data types) rather than at them: a floor set to the measured value can never fail,
 * and one set just under it fails on every legitimate change to the source.
 *
 * The segment floors *do* differ, and deliberately: v2.6 adds eClaims and Materials Management, so it must
 * clear a higher bar than v2.5.1 or it could miss two whole chapters and still pass.
 */
const EDITIONS = {
  V251: {
    slug: 'v251',
    title: 'ANSI/HL7 V2.5.1-2007',
    floors: { segments: 140, datatypes: 70, structures: 300, codeTables: 100 },
  },
  V26: {
    slug: 'v26',
    title: 'ANSI/HL7 V2.6-2007',
    floors: { segments: 150, datatypes: 70, structures: 300, codeTables: 100 },
  },
}

/** Optionality codes HL7 uses in the OPT column. `B` is "backward compatibility", `W` withdrawn. */
const OPTIONALITY = new Set(['R', 'O', 'C', 'B', 'W', 'X', 'C(a/b)'])

/**
 * Tables excluded by name, with the reason, because the source renders them in a way no parse can read
 * honestly. Kept as an explicit list rather than a silent tolerance: an omission somebody chose is reviewable,
 * and the density gate stays absolute for everything else.
 *
 * `MA`'s first component carries no sequence cell at all — the digit is rendered detached from the column,
 * some 200pt to its right — so component 1 cannot be identified from the table. Inferring it from "the next
 * number in the run" would be guessing at conformance data, which is the one thing this import must not do.
 */
const EXCLUDED = new Map([['MA', 'component 1 carries no sequence cell in the source rendering']])

/** The column a cell belongs to: the rightmost column starting at or before it, within a tolerance. */
function columnFor(x, columns) {
  let best = null
  for (const [name, cx] of columns) {
    if (x >= cx - 6 && (best === null || cx > best.cx)) best = { name, cx }
  }

  return best?.name ?? null
}

/** A table row's cells keyed by column name, with the trailing column absorbing everything to its right. */
function cellsByColumn(row, columns) {
  const grouped = new Map()
  for (const cell of row.cells) {
    const name = columnFor(cell.x, columns)
    if (name === null) continue
    if (!grouped.has(name)) grouped.set(name, [])
    grouped.get(name).push(cell)
  }

  const out = {}
  for (const [name, cells] of grouped) out[name] = joinCells(cells)
  return out
}

/**
 * Parse one attribute/component row, or null where it is not one.
 *
 * `SEQ` and `ITEM#`/`SEC.REF.` anchor it: a numbered first cell is necessary but not sufficient, since prose and
 * message-structure tables also begin with numbers.
 */
/**
 * The optionality code, or null where the cell holds something that is not one.
 *
 * An empty cell is legitimate — `NSC-2` prints none — and returns the empty string rather than null, so the
 * caller can tell "no value stated" from "not an optionality column". A field kept only for backward
 * compatibility is written `(B) R`, marking the deprecation alongside the code that still applies; the marker
 * is stripped so the code beneath it is read. `C(a/b)` is *not* stripped, being a real conditional form.
 */
function normaliseOptionality(raw) {
  const text = raw.trim().toUpperCase()
  if (text === '' || OPTIONALITY.has(text)) return text

  const withoutMarker = text.replace(/^\([A-Z]\)\s*/, '')
  return OPTIONALITY.has(withoutMarker) ? withoutMarker : null
}

/**
 * Recover the trailing name column where a centred header put its anchor to the right of its own content.
 *
 * The header labels are not consistently aligned: PID's `ELEMENT NAME` sits at the same x as its values, while
 * ORC's is centred at x=377 over values starting at x=307. Assigning by anchor alone therefore folded every
 * ORC element name into the `ITEM#` cell, so no row parsed and the segment vanished silently — along with 40
 * others. The values themselves are unambiguous (`ITEM#` is exactly five digits, `TBL#` at most four), so the
 * name is recovered from whatever trails them.
 */
function recoverTrailingName(cells, kind) {
  const nameKey = kind === 'segment' ? 'ELEMENTNAME' : 'COMPONENTNAME'
  if ((cells[nameKey] ?? '').trim()) return cells

  for (const [key, pattern] of [
    ['ITEM', /^(\d{5})\s*(\S.*)$/],
    ['TBL', /^(\d{1,4})\s+(\S.*)$/],
    ['OPT', /^([A-Z])\s+(\S.*)$/],
  ]) {
    const match = pattern.exec((cells[key] ?? '').trim())
    if (match) {
      return { ...cells, [key]: match[1], [nameKey]: match[2] }
    }
  }

  return cells
}

function parseRow(rawCells, kind) {
  const cells = recoverTrailingName(rawCells, kind)

  // `ADD` numbers its single repeating field `1-n`, so the sequence is the leading integer, not the whole cell.
  const seqMatch = /^(\d+)/.exec((cells.SEQ ?? '').trim())
  const seq = seqMatch === null ? Number.NaN : Number(seqMatch[1])
  if (!Number.isInteger(seq) || seq < 1) return null

  // Keys are the *canonical* header names — whitespace and `#` stripped — because that is how columnsOf
  // recorded them. Looking up "ELEMENT NAME" here returned undefined for every row, and since an unparseable
  // row was then treated as the end of its table, the import completed successfully with zero segments and no
  // error to explain it.
  // The component tables carry `COMMENTS` and `SEC.REF.` columns after the name, and the rightmost declared
  // column absorbs everything to its right — so a component name arrives as "Street Address 2.A.67". Declaring
  // those two as columns of their own is the obvious fix and it perturbs the assignment of neighbouring
  // tables (AD lost five of its components to it), so the section reference is trimmed off the name instead.
  const name = ((kind === 'segment' ? cells.ELEMENTNAME : cells.COMPONENTNAME) ?? '')
    .trim()
    .replace(/\s+\d+\.[A-Z]\.[\d.]+$/, '')
    .trim()
  if (!name) return null

  // A position the standard holds back carries a sequence number and a note, and nothing else — OBX-20 to
  // OBX-22 are "Reserved for harmonization with V2.6". Real rows, so they keep the sequence dense; recorded
  // with every attribute null, because the standard states none.
  if (/^reserved\b/i.test(name)) {
    return {
      seq,
      len: null,
      dt: null,
      opt: '',
      repeats: false,
      maxRepeats: null,
      table: null,
      item: null,
      name,
      reserved: true,
    }
  }

  // For a segment row the five-digit ITEM# is the strongest anchor available — HL7's own element identifier —
  // so it is required. That is what lets optionality be *absent* without letting prose in: NSC-2 prints no OPT
  // value at all, and rejecting the row over it punched a hole in the segment.
  const item = (cells.ITEM ?? '').trim()
  if (kind === 'segment' && !/^\d{5}$/.test(item)) return null

  const len = cells.LEN === undefined ? null : Number(cells.LEN.replace(/[^\d]/g, ''))
  // `varies` renders with its final `s` on a baseline of its own, so the cell arrives as `varie` — the one
  // truncation in 2,528 rows, found by the data-type check rather than by any structural rule. Restored rather
  // than excluded because `varies` is the only type the standard spells beginning that way, so nothing is
  // being guessed; widening the row tolerance to catch the stray glyph would risk merging genuine rows.
  const dt = (cells.DT ?? '').trim().replace(/^varie$/i, 'varies')
  const opt = normaliseOptionality(cells.OPT ?? '')
  if (opt === null) return null
  if (dt !== '' && !/^[A-Za-z][A-Za-z0-9_]{0,11}$/.test(dt)) return null
  // A component with neither length nor type is prose unless it states an optionality — and a *withdrawn* one
  // states `W` and nothing else. v2.6 withdrew the whole CE data type and XTN's first component, so rejecting
  // that shape lost CE entirely (while MSA-6 still names it as its type) and punched a hole in XTN.
  if (kind === 'datatype' && dt === '' && len === null && opt === '') return null

  // RP/ carries `Y` for "repeats without limit", `Y/n` for a bounded count, or occasionally a bare number;
  // absent means the field does not repeat.
  //
  // The `Y/n` form was read as unbounded until 2026-08-14, because only a bare number was parsed — which
  // captured one field in v2.5.1 and two in v2.6 while the source carries 35 bounded cells in each. Probed
  // against the PDFs directly rather than inferred: `Y/2` x9, `Y/3` x8, `Y/5` x4, `Y/8` x4, up to `Y/200`.
  const rp = (cells['RP/'] ?? '').trim()
  const bound = /^Y\s*\/\s*(\d+)$/i.exec(rp)
  const table = (cells.TBL ?? '').trim()
  return {
    seq,
    len: Number.isFinite(len) && len > 0 ? len : null,
    dt: dt === '' ? null : dt,
    opt,
    repeats: rp !== '',
    maxRepeats: bound ? Number(bound[1]) : /^\d+$/.test(rp) ? Number(rp) : null,
    table: /^\d{1,4}$/.test(table) ? table.padStart(4, '0') : null,
    item: item || null,
    name: name.replace(/\s+/g, ' '),
  }
}

/**
 * The attributes written to the resource, in the standard's own column order.
 *
 * **Narrower than the row the importer works with, deliberately.** Two things are read during the import and
 * then dropped rather than emitted, because nothing reads them back and both are the parts of an attribute
 * table closest to HL7's own text: the five-digit **ITEM#**, which anchors a segment row and carries the
 * "one ITEM# names one element" invariant, and a segment's **published name and section**, which the index
 * supplies for the report the run prints. See `standards/README.md` for the licence position that makes
 * "carried and unused" the wrong trade here.
 *
 * Keys absent from a row stay absent — `reserved` appears only on reserved positions — so this narrows the
 * shape without otherwise reshaping it.
 */
const EMITTED_KEYS = [
  'seq',
  'len',
  'dt',
  'opt',
  'repeats',
  'maxRepeats',
  'table',
  'name',
  'reserved',
]

const emitted = (row) =>
  Object.fromEntries(EMITTED_KEYS.filter((key) => key in row).map((key) => [key, row[key]]))

/**
 * Every attribute or component table in one document.
 *
 * The owner of a table is the id in the nearest preceding `HL7 Attribute Table – XXX` heading. Rows continue
 * onto later pages, where the *column header* repeats but the segment heading does not — so the owner is
 * carried forward, and that is precisely where a naive importer goes wrong: a page holding some other table
 * inherits the previous owner and its rows are silently attributed to the wrong segment.
 *
 * Two things prevent that here. A row is only taken when it sits under a column header seen on *this* page, and
 * a carried-forward owner is only continued while the sequence numbers keep ascending. Anything else ends the
 * table. The density and uniqueness checks in `validate` are the backstop.
 */
async function tablesIn(bytes, kind) {
  // Whitespace-tolerant throughout: pdfjs emits a heading as several text items and they are joined with a
  // space, so "HL7 Attribute Table" can arrive with runs of spaces inside it. A pattern with literal single
  // spaces matches nothing, silently, and yields an import of zero segments that looks like a parsing failure
  // somewhere else entirely.
  const headingPattern =
    kind === 'segment'
      ? /HL7\s+Attribute\s+Table\s*[-–—]\s*([A-Z][A-Z0-9]{2})\b/
      : /HL7\s+Component\s+Table\s*[-–—]\s*([A-Z][A-Za-z0-9_]{1,11})\b/
  // Canonical (hash-free) column keys — see canonicalHeader.
  const required =
    kind === 'segment'
      ? ['SEQ', 'LEN', 'DT', 'OPT', 'ITEM', 'ELEMENTNAME']
      : ['SEQ', 'LEN', 'DT', 'OPT', 'COMPONENTNAME']
  const optional = kind === 'segment' ? ['RP/', 'TBL'] : ['TBL']

  // `destroy` lives on the loading task rather than the document, so the task is kept to release the worker.
  const task = getDocument({ data: bytes, useSystemFonts: true, verbosity: 0 })
  const doc = await task.promise
  const tables = new Map()
  const dropped = []
  let owner = null

  for (let n = 1; n <= doc.numPages; n += 1) {
    const rows = rowsOf(await (await doc.getPage(n)).getTextContent(), n)
    let columns = null
    let lastSeq = 0
    let lastY = null

    for (const row of rows) {
      const heading = headingPattern.exec(row.text)
      if (heading) {
        // A segment is *defined* once and then illustrated: "OBX – Observation/Result Example - TIM Category",
        // "RXA – Segment Uses in Vaccine Messages". Those variants restate the table with their own rows
        // renumbered from 1, which lands on the real segment as duplicates.
        //
        // The first table for an id is the definition, so later ones are skipped by that rule rather than by
        // matching their titles — there is no closing set of words for "this one is illustrative", and a
        // pattern list would fail open on the next phrasing.
        owner = tables.has(heading[1]) ? null : heading[1]
        columns = null
        lastSeq = 0
        continue
      }

      const header = columnsOf(row, required, optional)
      if (header) {
        // Restate the column positions and re-open the table; a header with no known owner is a table we are
        // not tracking, and its rows must not be attributed to whatever came before.
        columns = owner === null ? null : header
        continue
      }

      if (columns === null) continue

      const cells = cellsByColumn(row, columns)
      const parsed = parseRow(cells, kind)
      if (parsed === null) {
        // A long element name wraps onto a second line, which has no SEQ. Treating that as the end of the
        // table truncated 39 segments and left contiguous gaps mid-sequence — so a nameless-but-named row is
        // appended to the row above instead, and anything else is merely skipped.
        //
        // Skipping rather than closing is safe because the ascending-sequence rule below is what actually
        // guards against a foreign table: its rows restart at 1 and cannot continue this one.
        const continuation = (
          (kind === 'segment' ? cells.ELEMENTNAME : cells.COMPONENTNAME) ?? ''
        ).trim()
        const priorRows = tables.get(owner)
        // Adjacency is what makes this safe. Unbounded, it swallowed page footers ("Health Level Seven,
        // Version 2.5.1 © 2007…", "Page 7-91 April 2007.") and the component prose printed under a table into
        // the last element's name. A wrapped name sits on the very next line, so one line-height is the whole
        // licence; the furniture test is belt-and-braces for a table whose last row abuts its own footer.
        const adjacent = lastY !== null && lastY - row.y > 0 && lastY - row.y < 16
        if (
          continuation &&
          adjacent &&
          cells.SEQ === undefined &&
          priorRows?.length &&
          lastSeq > 0 &&
          !isPageFurniture(continuation)
        ) {
          const last = priorRows[priorRows.length - 1]
          last.name = `${last.name} ${continuation}`.replace(/\s+/g, ' ')
          lastY = row.y
        }

        continue
      }

      if (parsed.seq <= lastSeq) {
        // A different table's rows, under a header we are still holding. End here rather than absorbing them.
        dropped.push({ owner, seq: parsed.seq, name: parsed.name, why: 'sequence did not ascend' })
        columns = null
        continue
      }

      lastSeq = parsed.seq
      lastY = row.y
      if (!tables.has(owner)) tables.set(owner, [])
      tables.get(owner).push(parsed)
    }
  }

  await task.destroy()
  return { tables, dropped }
}

/**
 * Structural checks that must all hold, because a mis-attributed row looks exactly like a correct one.
 *
 * Returns the failures rather than throwing, so the report names every problem at once instead of one per run.
 */
function validate(entries, label) {
  const failures = []
  for (const [owner, rows] of entries) {
    const seqs = rows.map((r) => r.seq)
    const unique = new Set(seqs)
    if (unique.size !== seqs.length) {
      failures.push(`${label} ${owner}: duplicate sequence numbers`)
    }

    const max = Math.max(...seqs)
    const missing = [...Array(max).keys()].map((i) => i + 1).filter((i) => !unique.has(i))
    if (missing.length > 0) {
      failures.push(
        `${label} ${owner}: missing ${missing.length} of ${max} (${missing.slice(0, 8).join(', ')})`,
      )
    }
  }

  return failures
}

/**
 * Data types HL7 states inline rather than in a component table of its own: the primitives, plus the
 * placeholder `varies`. Anything outside this and the component tables is a misread cell.
 */
const PRIMITIVE_TYPES = new Set([
  'ST',
  'TX',
  'FT',
  'NM',
  'SI',
  'ID',
  'IS',
  'DT',
  'DTM',
  'TM',
  'TS',
  'GTS',
  'SNM',
  'SAD',
  'varies',
  '-',
])

/**
 * Every DT cell names a type the standard defines somewhere.
 *
 * This is the check that catches a *truncated* cell, which nothing structural can see: OBX-5's type imported as
 * `varie`, one character short, in a row that was otherwise perfect — dense sequence, right length, right item
 * number. A value that looks like a type but is not one is exactly what a positional parse yields when a glyph
 * lands outside its column, and no density or uniqueness rule can notice.
 */
function unknownDatatypes(tables, datatypes) {
  // Case-folded: v2.6's MFA-5 writes the placeholder as `Varies` where OBX-5 writes `varies`, and both are the
  // same non-type.
  const known = new Set([...datatypes.keys(), ...PRIMITIVE_TYPES].map((t) => t.toUpperCase()))
  const bad = new Map()
  for (const [owner, rows] of tables) {
    for (const row of rows) {
      if (row.dt !== null && !known.has(row.dt.toUpperCase())) {
        bad.set(row.dt, `${owner}-${row.seq} (${row.name})`)
      }
    }
  }

  return [...bad].map(([dt, where]) => `unknown data type "${dt}" at ${where}`)
}

/**
 * An ITEM# identifies a *data element*, and the same element legitimately appears in several segments — so a
 * repeat is not a defect. What must hold is that every occurrence names the same element.
 *
 * The first version of this check treated any repeat as cross-attribution and reported 154 failures against a
 * correct import: `00696` is "Query Tag" in QAK, QPD, EQL, ERQ, SPR and VTQ, exactly as HL7 intends. The guard
 * asserted more than the truth, which reads identically to a real defect — hence the name comparison, which
 * still catches two tables being merged because merged rows carry *different* names under one number.
 */
/**
 * An element name reduced to what two chapters must agree on.
 *
 * The standard writes the same element slightly differently in different chapters — `Set ID – OBX` against
 * `Set ID - OBX`, and a trailing `*` marking a footnote — and those are typography, not disagreement. Compared
 * without them, so the check reports genuine conflicts rather than dashes.
 */
function comparableName(name) {
  // The curly apostrophe matters as much as the dashes: v2.6 sets "Mother's Maiden Name" straight in PID and
  // curly in GT1, which read as two elements sharing one ITEM#.
  return name
    .replace(/[‐-―]/g, '-')
    .replace(/[’‘‛]/g, "'")
    .replace(/[*†‡]/g, '')
    .replace(/\s+/g, ' ')
    .trim()
    .toUpperCase()
}

function inconsistentItemNumbers(segments) {
  const seen = new Map()
  const clashes = []
  for (const [segment, rows] of segments) {
    for (const row of rows) {
      if (row.item === null) continue
      const prior = seen.get(row.item)
      if (prior === undefined) {
        seen.set(row.item, { segment, name: row.name })
      } else if (comparableName(prior.name) !== comparableName(row.name)) {
        clashes.push(
          `${row.item}: "${prior.name}" in ${prior.segment} but "${row.name}" in ${segment}`,
        )
      }
    }
  }

  return clashes
}

/**
 * The consolidated segment index in Appendix A §A.4: `ID  Name  Section`.
 *
 * **Scoped to §A.4 deliberately.** Appendix A carries several indexes in the same shape, and §A.3 immediately
 * before it lists *message types* — `ACK`, `ORM`, `ORU`, `VXU` and the rest. Reading the appendix whole made
 * those look like segments with no field table, which is both wrong and actively misleading: it inflated the
 * "not found" list to 147 entries and hid how few segments were genuinely missing.
 */
async function segmentIndex(bytes) {
  const task = getDocument({ data: bytes, useSystemFonts: true, verbosity: 0 })
  const doc = await task.promise
  const found = new Map()
  let inSegments = false

  for (let n = 1; n <= doc.numPages; n += 1) {
    for (const row of rowsOf(await (await doc.getPage(n)).getTextContent(), n)) {
      // The contents page lists both headings before either section starts, so a heading only counts once the
      // body is reached — which the trailing dot leaders of a contents entry give away.
      const heading = /^A\.(\d)\s+([A-Z][A-Z0-9 -]+?)\s*\.{0,3}\s*$/.exec(row.text)
      if (heading) {
        inSegments = heading[1] === '4' && /SEGMENT/i.test(heading[2])
        continue
      }

      if (!inSegments) continue
      const m = /^([A-Z][A-Z0-9]{2})\s+(\S.*?)\s+(\d+\.\d[\d.]*)$/.exec(row.text)
      if (m) found.set(m[1], { name: m[2].replace(/\s+/g, ' '), section: m[3] })
    }
  }

  await task.destroy()
  return found
}

/**
 * HL7 Table 0354 inverted: the message structure carrying each `CODE^EVENT`.
 *
 * The table is published the other way round — one row per structure, listing the trigger events that use it —
 * so reading it requires inverting, and reading it *without* inverting yields confident nonsense. That is the
 * same warning `Hl7MessageStructures` carries about the eleven entries hand-sourced from this table before it
 * was imported.
 *
 * ANCHORED ON TWO LINES, not one: `HL7 Table 0354` appears several times in Chapter 2 as a cross-reference
 * before the table itself, and starting at the first mention reads whatever prose follows it. The heading
 * *followed by* the `Value Events Comment` column header is the table and nothing else is.
 *
 * THE MESSAGE CODE COMES FROM THE STRUCTURE'S OWN PREFIX — `ADT_A01` carries `ADT^A01` — and a row that cannot
 * supply one that way is refused rather than guessed at. `ACK` is the standing case: its Events cell reads
 * "Varies", because an acknowledgement takes the trigger of whatever it answers, and the hand-written map
 * states it by message code alone for exactly that reason.
 */
async function messageStructures(bytes) {
  const task = getDocument({ data: bytes, useSystemFonts: true, verbosity: 0 })
  const doc = await task.promise
  const lines = []
  for (let n = 1; n <= doc.numPages; n += 1) {
    for (const row of rowsOf(await (await doc.getPage(n)).getTextContent(), n)) lines.push(row.text)
  }

  await task.destroy()

  const entries = new Map()
  const dropped = []
  // Keys the table contradicted itself on stay out for good: without this a third row naming the same event
  // would find the key absent and put back exactly the answer that was just refused.
  const conflicted = new Set()
  const start = lines.findIndex(
    (line, i) => /HL7 Table 0354/i.test(line) && /^Value\s+Events/i.test(lines[i + 1] ?? ''),
  )
  if (start < 0) return { entries, dropped }

  // The table ends where its rows do. Page furniture interleaves without ending it; a short run of genuine
  // non-rows does, which is what stops this reading the next table's contents as more structures.
  let misses = 0
  for (let i = start + 2; i < lines.length && misses < 6; i += 1) {
    const line = lines[i]
    if (isPageFurniture(line)) continue

    const row = /^([A-Z][A-Z0-9]{2}(?:_[A-Z0-9]{3})?)\s+([A-Za-z0-9, ]+?)\s*$/.exec(line)
    if (!row) {
      misses += 1
      continue
    }

    misses = 0
    const [, structure, eventText] = row
    const events = eventText
      .split(',')
      .map((e) => e.trim())
      .filter(Boolean)
    if (!structure.includes('_') || !events.every((e) => /^[A-Z][A-Z0-9]{2}$/.test(e))) {
      dropped.push({ owner: structure, seq: 0, name: eventText, why: 'no message code derivable' })
      continue
    }

    const code = structure.slice(0, structure.indexOf('_'))
    for (const event of events) {
      const key = `${code}^${event}`
      if (conflicted.has(key)) continue

      // The published table lists one event under two structures at least once (v2.6's RPI^I04). Which applies
      // is not something this import can decide, so it states neither and says so.
      if (entries.has(key) && entries.get(key) !== structure) {
        dropped.push({
          owner: key,
          seq: 0,
          name: `${entries.get(key)} and ${structure}`,
          why: 'the table gives one trigger event two structures',
        })
        entries.delete(key)
        conflicted.add(key)
        continue
      }

      entries.set(key, structure)
    }
  }

  return { entries, dropped }
}

/** Every row of one PDF, tagged with the page it came from. */
async function rowsIn(bytes) {
  const task = getDocument({ data: bytes, useSystemFonts: true, verbosity: 0 })
  const doc = await task.promise
  const rows = []
  for (let n = 1; n <= doc.numPages; n += 1) {
    rows.push(...rowsOf(await (await doc.getPage(n)).getTextContent(), n))
  }

  await task.destroy()
  return rows
}

function sha256(bytes) {
  return createHash('sha256').update(bytes).digest('hex')
}

/**
 * The edition a directory holds, decided by the prefix its chapters carry rather than by an argument.
 *
 * Taking it from the files means the output cannot be labelled as the wrong edition by a mistyped flag, which
 * matters more here than convenience: a resource named `v26` holding v2.5.1's lengths is the precise failure
 * this whole change exists to prevent.
 */
function editionOf(files) {
  const prefixes = new Set(
    files.map((f) => /^(V\d+)_/i.exec(f)?.[1]?.toUpperCase()).filter((p) => p !== undefined),
  )
  if (prefixes.size !== 1) {
    return { error: `expected one edition of PDFs, found ${[...prefixes].join(', ') || 'none'}` }
  }

  const [prefix] = prefixes
  const edition = EDITIONS[prefix]
  return edition ? { prefix, ...edition } : { error: `unknown edition prefix ${prefix}` }
}

async function main() {
  const dir = process.argv[2]
  if (!dir) {
    console.error(
      'Usage: node scripts/import-hl7-tables.mjs "<directory holding V251_*.pdf or V26_*.pdf>"',
    )
    process.exit(2)
  }

  const files = readdirSync(dir)
    .filter((f) => /^V\d+_.*\.pdf$/i.test(f))
    .sort()
  const edition = editionOf(files)
  if (edition.error) {
    console.error(`${dir}: ${edition.error}`)
    process.exit(2)
  }

  const outSegments = join(OUT_DIR, `hl7-${edition.slug}-segments.jsonl`)
  const outDatatypes = join(OUT_DIR, `hl7-${edition.slug}-datatypes.jsonl`)
  const outStructures = join(OUT_DIR, `hl7-${edition.slug}-structures.jsonl`)
  const outCodes = join(OUT_DIR, `hl7-${edition.slug}-codes.jsonl`)
  const outProvenance = join(OUT_DIR, `hl7-${edition.slug}-tables.provenance.md`)
  process.stderr.write(`Reading ${edition.title} from ${files.length} files\n`)

  const hashes = []
  const segments = new Map()
  const datatypes = new Map()
  const dropped = []
  let index = new Map()
  let structures = new Map()
  // Two independent readings. `appendixCodes` is the source of record; `chapterCodes` corroborates it and its
  // disagreements are reported in the provenance file. See lib/hl7-code-tables.mjs for why the appendix wins.
  const chapterCodes = new Map()
  let appendixCodes = new Map()

  for (const file of files) {
    const bytes = new Uint8Array(readFileSync(join(dir, file)))
    hashes.push({ file, sha256: sha256(bytes) })

    let yielded
    if (/CH02A/i.test(file)) {
      const r = await tablesIn(bytes.slice(), 'datatype')
      for (const [k, v] of r.tables) datatypes.set(k, v)
      dropped.push(...r.dropped)

      // Chapter 2A defines the data types and states the code tables several of them bind, so it carries both.
      const c = readChapterCodeTables(await rowsIn(bytes.slice()))
      for (const [k, v] of c.tables) if (!chapterCodes.has(k)) chapterCodes.set(k, v)
      yielded = `${r.tables.size} data types, ${c.tables.size} code tables`
    } else if (/Appendix_A/i.test(file)) {
      index = await segmentIndex(bytes.slice())

      // The consolidated Data Definition Tables, which is where the code tables are actually read from.
      const c = readAppendixCodeTables(await rowsIn(bytes.slice()))
      appendixCodes = c.tables
      dropped.push(...c.dropped)
      yielded = `${index.size} index entries, ${c.tables.size} code tables`
    } else if (/CH\d\d[A-Z]/i.test(file)) {
      // v2.6 adds CH02B (Conformance), which carries no segment tables. Excluded explicitly so a future
      // lettered chapter is a decision rather than something the CH\d\d pattern silently swallows.
      yielded = 'skipped (no segment tables)'
    } else if (/CH\d\d/i.test(file)) {
      const r = await tablesIn(bytes.slice(), 'segment')
      for (const [k, v] of r.tables) if (!segments.has(k)) segments.set(k, v)
      dropped.push(...r.dropped)

      const c = readChapterCodeTables(await rowsIn(bytes.slice()))
      for (const [k, v] of c.tables) if (!chapterCodes.has(k)) chapterCodes.set(k, v)
      yielded = `${r.tables.size} segments, ${c.tables.size} code tables`

      // Chapter 2 carries both: the control segments *and* Table 0354. Two passes over one file rather than a
      // branch, because making it a branch cost the chapter's segment tables — MSH among them — and the segment
      // floor is high enough that losing thirteen of them still cleared it.
      if (/CH02[^A-Z]/i.test(file)) {
        const t = await messageStructures(bytes.slice())
        structures = t.entries
        dropped.push(...t.dropped)
        yielded += `; ${t.entries.size} message structures`
      }
    } else {
      yielded = 'skipped'
    }

    process.stderr.write(`  ${file.padEnd(22)} ${yielded}\n`)
  }

  for (const id of EXCLUDED.keys()) {
    segments.delete(id)
    datatypes.delete(id)
  }

  // **Appendix A is the source of record for code tables**, with the chapters' reading kept only to corroborate
  // it. A table stating a range convention that has not been sourced is dropped and named, never shipped as a
  // literal: taken literally, `99zzz or L` is a code nobody sends and every sender of a local code is reported.
  const codes = new Map()
  for (const [table, values] of appendixCodes) {
    const expanded = expandRanges(values)
    if (expanded === null) {
      dropped.push({
        owner: `table ${table}`,
        seq: 0,
        name: values.find((v) => LOOKS_LIKE_A_RANGE.test(v)) ?? '',
        why: 'states a range convention this import has not sourced',
      })
      continue
    }

    codes.set(table, expanded)
  }

  const differing = disagreements(chapterCodes, appendixCodes)

  const failures = [
    ...validate(segments, 'segment'),
    ...validate(datatypes, 'datatype'),
    ...inconsistentItemNumbers(segments).map((c) => `one ITEM# naming two elements — ${c}`),
    ...unknownDatatypes(segments, datatypes),
    ...unknownDatatypes(datatypes, datatypes),
  ]
  if (index.size === 0) failures.push('Appendix A gave no segment index')
  if (codes.size < edition.floors.codeTables) {
    failures.push(
      `only ${codes.size} HL7-defined code tables found; ${edition.title} should give at least ` +
        `${edition.floors.codeTables}`,
    )
  }

  if (structures.size < edition.floors.structures) {
    failures.push(
      `only ${structures.size} message structures found; ${edition.title} should give at least ` +
        `${edition.floors.structures} from Table 0354`,
    )
  }

  // An empty result is a failure, not an empty answer. An unparseable row ends its table by design, so a single
  // wrong column key silently turns every table into nothing and the run *succeeds* — which is exactly what it
  // did. A floor stated against the standard's own scale is what makes that loud.
  if (segments.size < edition.floors.segments)
    failures.push(
      `only ${segments.size} segments found; ${edition.title} should give at least ${edition.floors.segments}`,
    )
  if (datatypes.size < edition.floors.datatypes)
    failures.push(
      `only ${datatypes.size} data types found; ${edition.title} should give at least ${edition.floors.datatypes}`,
    )

  if (failures.length > 0) {
    console.error(`\nImport REFUSED — ${failures.length} structural failure(s); nothing written:\n`)
    for (const f of failures.slice(0, 40)) console.error(`  ${f}`)
    if (failures.length > 40) console.error(`  ... and ${failures.length - 40} more`)

    // Naming what is absent, because "95 of ~135" says a table was missed without saying which — and the
    // answer is usually a shape the parser does not yet recognise rather than 40 unrelated problems.
    const absent = [...index.keys()].filter((id) => !segments.has(id)).sort()
    if (absent.length > 0) {
      console.error(`\n  Segment ids in the index with no field table (${absent.length}):`)
      console.error(`    ${absent.join(' ')}`)
    }

    console.error(`\n  Data types imported (${datatypes.size}):`)
    console.error(`    ${[...datatypes.keys()].sort().join(' ')}`)

    process.exit(1)
  }

  const segLines = [...segments.entries()]
    .sort(([a], [b]) => a.localeCompare(b))
    .map(([id, fields]) =>
      JSON.stringify({
        id,
        fields: fields.sort((a, b) => a.seq - b.seq).map(emitted),
      }),
    )
  const dtLines = [...datatypes.entries()]
    .sort(([a], [b]) => a.localeCompare(b))
    .map(([id, components]) =>
      JSON.stringify({ id, components: components.sort((a, b) => a.seq - b.seq).map(emitted) }),
    )
  const structureLines = [...structures.entries()]
    .sort(([a], [b]) => a.localeCompare(b))
    .map(([type, structure]) => JSON.stringify({ type, structure }))

  // `patterns` is written only where a table states a range, so the overwhelming majority of lines keep the
  // shape they always had and a diff shows the tables that actually gained one.
  const codeLines = [...codes.entries()]
    .sort(([a], [b]) => a.localeCompare(b))
    .map(([table, { codes: values, patterns }]) =>
      JSON.stringify(
        patterns.length > 0 ? { table, codes: values, patterns } : { table, codes: values },
      ),
    )

  writeFileSync(outCodes, `${codeLines.join('\n')}\n`)
  writeFileSync(outStructures, `${structureLines.join('\n')}\n`)
  writeFileSync(outSegments, `${segLines.join('\n')}\n`)
  writeFileSync(outDatatypes, `${dtLines.join('\n')}\n`)

  const codeCount = [...codes.values()].reduce((n, v) => n + v.codes.length, 0)
  const patternCount = [...codes.values()].reduce((n, v) => n + v.patterns.length, 0)
  const fieldCount = [...segments.values()].reduce((n, f) => n + f.length, 0)
  const componentCount = [...datatypes.values()].reduce((n, c) => n + c.length, 0)
  const indexOnly = [...index.keys()].filter((id) => !segments.has(id)).sort()

  writeFileSync(
    outProvenance,
    `# ${edition.title} published tables — provenance

\`hl7-${edition.slug}-segments.jsonl\`, \`-datatypes.jsonl\`, \`-structures.jsonl\` and \`-codes.jsonl\` are
**derived data**, not hand-authored. Re-generate them with:

\`\`\`
node app/scripts/import-hl7-tables.mjs "<directory holding ${edition.prefix}_*.pdf>"
\`\`\`

## Source

${edition.title}, obtained under HL7's no-cost licence.

**The source is deliberately absent from this repository and must stay so.** That licence forbids
redistribution; see the HL7 row in [\`standards/README.md\`](../../../standards/README.md), which is the
authoritative statement of what may be done with the text. Supply your own licensed copy's directory to re-run
the import. The per-file hashes below identify the edition these values were read from, so another copy can be
checked against it.

## What was imported

| | |
|---|---|
| Segments with a field table | ${segments.size} |
| Field definitions | ${fieldCount} |
| Data types with a component table | ${datatypes.size} |
| Component definitions | ${componentCount} |
| Segment ids in the Appendix A index | ${index.size} |
| Index entries with no field table | ${indexOnly.length} |
| Message structures (Table 0354) | ${structures.size} |
| HL7-defined code tables | ${codes.size} |
| Code values | ${codeCount} |
| Range patterns | ${patternCount} |

**The code tables are read from Appendix A's consolidated Data Definition Tables, not from the chapters.** Both
renderings exist and the appendix is the better one: it repeats its column header on every page, every row
restates its own table number, and it classifies each table HL7-defined or user-defined in a column of its own.
The chapters have none of those properties, and HL7 prints with mirrored margins — so a chapter table whose
header row does not repeat is truncated at a page break with nothing to say so. Table 0396 shipped as a single
value that way.

The chapters are still read, purely to corroborate. Where the two disagree the appendix is taken and the
disagreement is listed here, because a disagreement is worth a reader's attention even when it is not worth
refusing the table over.

${
  differing.length === 0
    ? 'The two readings agree on every table.'
    : `Tables the two readings differ on (${differing.length}):\n\n` +
      differing
        .map(
          (d) =>
            `- \`${d.table}\` — ${d.missingFromChapter} value(s) the chapter reading missed` +
            (d.notInAppendix.length > 0
              ? `; ${d.notInAppendix.length} the appendix does not carry (${d.notInAppendix.slice(0, 5).join(', ')})`
              : ''),
        )
        .join('\n')
}

**A range convention is expanded, never shipped as a literal.** HL7 states a few tables' values as a shape
rather than a list — \`99zzz or L\`, \`ISOnnnn\`, \`HL7nnnn\`, \`NNxxx\` — and taking those literally rejects every
conformant sender of the codes they stand for. Each expansion carries its citation in
\`app/scripts/lib/hl7-code-tables.mjs\`; a range that has not been sourced drops its table rather than being
guessed at.

Every imported table is **dense**: its sequence numbers run 1..N with no gaps and no repeats, and no ITEM#
appears under two segments. The import refuses to write anything otherwise — see the header comment on the
importer for why that is the substance of this script rather than a formality.

**Read but not written**, because nothing consumes them and both are the parts of an attribute table closest to
HL7's own text: the five-digit **ITEM#** that anchors each segment row and carries the invariant above, and each
segment's **published name and defining section**, which the Appendix A index supplies for the counts above. The
emitted attributes are the ones a validation rule reasons over — see \`standards/README.md\`.

Excluded by name, because the source renders them unreadably rather than because they were missed:

${[...EXCLUDED].map(([id, why]) => `- \`${id}\` — ${why}`).join('\n')}

${
  indexOnly.length > 0
    ? `Segment ids the index lists but no chapter gives a field table for, so they carry no fields here:\n\n${indexOnly.map((id) => `\`${id}\``).join(', ')}\n`
    : ''
}${
      dropped.length > 0
        ? `\nRows read but excluded, named rather than silently dropped:\n\n${dropped
            .map((d) => `- \`${d.owner}\` seq ${d.seq} (${d.name}) — ${d.why}`)
            .join('\n')}\n`
        : ''
    }
## Source files

| File | SHA-256 |
|---|---|
${hashes.map((h) => `| \`${h.file}\` | \`${h.sha256}\` |`).join('\n')}
`,
  )

  process.stderr.write(
    `\nWrote ${segments.size} segments (${fieldCount} fields) and ${datatypes.size} data types ` +
      `(${componentCount} components).\n`,
  )
}

await main()
