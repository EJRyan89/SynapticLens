// Converts an RTMMS nomenclature export (.xlsx) into the JSON Lines term set the validator embeds.
//
// Usage:  node scripts/import-mdc-terms.mjs <rtmms_terms_expanded_*.xlsx>
//
// Use the *expanded* export: it carries ~48k codes against the base export's ~20k, and validating against the
// base alone would report perfectly valid terms as unknown. Lifecycle is graded from the Status column instead,
// so an unusual term comes back known-but-flagged rather than unknown.
//
// The .xlsx is read directly (it is a zip of XML) rather than via a spreadsheet library. That is a deliberate
// exception to the project's prefer-established-libraries rule: this is a dev-only, run-on-a-new-RTMMS-release
// script, the parse is a few dozen lines, and the candidate npm packages carry supply-chain noise the dependency
// gate would otherwise have to absorb. Revisit if this script grows.

import { createHash } from 'node:crypto'
import { execFileSync } from 'node:child_process'
import { mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { cellsOf } from './lib/xlsx-cells.mjs'
import { bodySiteCodes, codeForReferenceId, indexReferenceIds } from './lib/mdc-resolution.mjs'

const OUT_DIR = resolve(
  fileURLToPath(new URL('.', import.meta.url)),
  '../../src/SynapticLens.Hl7.Core/Resources',
)
const OUT_TERMS = join(OUT_DIR, 'mdc-terms.jsonl')
const OUT_PROVENANCE = join(OUT_DIR, 'mdc-terms.provenance.md')

/**
 * Every `code -> { refIds, status, uom, enumValues }` the workbook defines. Sheets are per ISO/IEEE 11073
 * partition but all share one schema, so they are found by their header row rather than by name — which also
 * skips the sheets (synonyms, enumerations) that do not carry a code/reference-ID pair.
 *
 * **A code may have several reference ids** — 6,703 of 48,289 do, where RTMMS publishes a synonym or a renaming.
 * Every one is collected: keeping only the first made `MDC-CodeNameMismatch` reject conformant messages that used
 * any of the others. The set is sorted rather than truncated, which is what actually makes a re-run deterministic.
 */
// Reported in the provenance file rather than kept private, so a future export that stops using this annotation
// — or starts using another — shows up as a changed count instead of passing unnoticed.
const refIdStats = { preferredAnnotationsStripped: 0 }

/**
 * RTMMS's placeholder for "this unit has no UCUM spelling", written as a lozenge.
 *
 * Dropped rather than imported, the way the literal `0` is dropped from the body-site columns: it is a mark
 * meaning *absent*, and admitting it would give 49 units a spelling that every real message contradicts. No unit
 * carries it *alone* in this export — every one of the 49 also states real spellings — so dropping it never
 * empties a set. That is a property of this export rather than a promise about the next, which is why the count
 * is reported below instead of assumed.
 */
const NO_UCUM_SPELLING = '◊'

const ucumStats = {
  rowsMisaligned: 0,
  lozengesDropped: 0,
  unitsEmptiedByLozenge: 0,
  unitsUnresolved: 0,
}

/**
 * A reference id with RTMMS's preferred-synonym annotation removed.
 *
 * RTMMS marks the preferred synonym by appending `(Preferred)` to the *cell*, so the annotation arrives welded to
 * the name. It says which of several names to prefer; it is not part of any of them. Keeping it made the
 * validator reject the very spelling the nomenclature prefers — found only when IHE's own PCD-10 reference
 * message was validated.
 *
 * Applied to the unit column as well as the RefID one, and that is not incidental: units are stated partly *as
 * reference ids* and resolved through the same map, so stripping one side alone silently unresolved four terms'
 * unit lists. The annotation is a property of the cell format, not of one column.
 *
 * Anchored to the end and case-sensitive, matching every occurrence in the 2024-12-04 export: a future export
 * writing some other annotation should surface as a mismatch rather than be absorbed by a loose pattern.
 */
function withoutPreferredAnnotation(value) {
  const trimmed = (value ?? '').trim()
  const stripped = trimmed.replace(/\(Preferred\)$/, '').trim()
  if (stripped !== trimmed) refIdStats.preferredAnnotationsStripped++
  return stripped
}

/**
 * Every `unit reference id -> {UCUM spellings}` the workbook states, accumulated as the sheets are read.
 *
 * Global rather than per-term because the fact is about the *unit*, not about the metric whose row states it:
 * 17,286 rows say that `MDC_DIM_MILLI_L` is `mL`, and they agree. Keyed by reference id and resolved to codes
 * once the whole workbook has been read, for the same reason the unit lists are — a unit may be named before its
 * own term's row is reached.
 */
const ucumByUnitRef = new Map()

/**
 * Pairs one row's `UOM_MDC` and `UOM_UCUM` cells, adding each unit's spellings to {@link ucumByUnitRef}.
 *
 * **Two shapes, meaning different things.** Newlines separate *units*, and the two columns are parallel: entry
 * *i* of one names entry *i* of the other, in all 17,286 pairs this export states. Spaces separate *spellings of
 * the one unit* beside them — `MDC_DIM_BEAT_PER_MIN` is `{beat}/min {beats}/min 1/min /min`, four ways of
 * writing the same thing, and often written twice over in the same cell, so they are de-duplicated.
 *
 * A row whose two columns hold different numbers of entries is **skipped whole**, not zipped as far as the
 * shorter one: position is the only thing joining a spelling to its unit, so a length disagreement means the
 * pairing is unknown rather than partial. This export has no such row; the count is reported so that a future
 * one that does shows up as a number rather than as silently shifted spellings.
 */
function collectUcum(uomCell, ucumCell) {
  const units = uomCell
    .split('\n')
    .map((u) => withoutPreferredAnnotation(u))
    .filter(Boolean)
  const spellings = ucumCell
    .split('\n')
    .map((u) => u.trim())
    .filter(Boolean)
  if (units.length === 0 || spellings.length === 0) return
  if (units.length !== spellings.length) {
    ucumStats.rowsMisaligned++
    return
  }

  for (let i = 0; i < units.length; i++) {
    let set = ucumByUnitRef.get(units[i])
    if (!set) {
      set = new Set()
      ucumByUnitRef.set(units[i], set)
    }
    for (const spelling of new Set(spellings[i].split(/\s+/).filter(Boolean))) {
      if (spelling === NO_UCUM_SPELLING) {
        ucumStats.lozengesDropped++
        continue
      }
      set.add(spelling)
    }
  }
}

function readTerms(xlsxPath) {
  const dir = mkdtempSync(join(tmpdir(), 'rtmms-'))
  try {
    execFileSync('unzip', ['-o', '-q', resolve(xlsxPath), '-d', dir])
    const sheetDir = join(dir, 'xl', 'worksheets')
    const terms = new Map()

    for (const file of readdirSync(sheetDir).filter((f) => f.endsWith('.xml'))) {
      const rows = readFileSync(join(sheetDir, file), 'utf8').split('<row').slice(1)
      if (rows.length === 0) continue

      const header = cellsOf(rows[0])
      const iCode = header.indexOf('CF_CODE10')
      const iRefId = header.indexOf('RefID')
      const iStatus = header.indexOf('Status')
      const iUom = header.indexOf('UOM_MDC')
      const iUcum = header.indexOf('UOM_UCUM')
      const iEnum = header.indexOf('EnumValCF_CODE10s')
      // Both body-site columns are read: the codes are what is kept, the reference ids only to cross-check them.
      const iSite = header.indexOf('BodySiteCF_CODE10s')
      const iSiteRef = header.indexOf('BodySiteRefIDs')
      if (iCode < 0 || iRefId < 0 || iStatus < 0) continue

      for (const row of rows.slice(1)) {
        const cells = cellsOf(row)
        const code = Number(cells[iCode])
        const refId = withoutPreferredAnnotation(cells[iRefId])
        if (!Number.isInteger(code) || code <= 0 || !refId) continue

        let term = terms.get(code)
        if (!term) {
          term = {
            refIds: new Set(),
            status: cells[iStatus] || 'Unknown',
            uom: new Set(),
            enumValues: new Set(),
            bodySites: new Set(),
            bodySiteRefs: new Set(),
          }
          terms.set(code, term)
        }
        term.refIds.add(refId)
        // RTMMS states the sites twice: already resolved to codes, and as reference ids. The codes are taken —
        // they are the publisher's own resolution — and the reference ids kept only so the two can be compared
        // after the workbook is read, since a disagreement means one of the readings is wrong.
        for (const site of bodySiteCodes(iSite < 0 ? '' : cells[iSite])) term.bodySites.add(site)
        for (const s of (iSiteRef < 0 ? '' : cells[iSiteRef] || '').split('\n')) {
          const siteRef = withoutPreferredAnnotation(s)
          if (siteRef && siteRef !== '0') term.bodySiteRefs.add(siteRef)
        }
        // The unit cell is a newline-separated list, and mixes numeric codes with reference ids; both are kept
        // as written here and normalised once the whole workbook is read (the refId->code map needs to be complete).
        for (const u of (iUom < 0 ? '' : cells[iUom] || '').split('\n')) {
          const unit = withoutPreferredAnnotation(u)
          if (unit) term.uom.add(unit)
        }
        // UOM_UCUM states, entry for entry, how the units in UOM_MDC are spelled in UCUM. The two are read
        // together rather than separately because the pairing *is* the data: neither column says which unit a
        // spelling belongs to, only their shared position does.
        collectUcum(iUom < 0 ? '' : cells[iUom] || '', iUcum < 0 ? '' : cells[iUcum] || '')
        // The enumerated-value cell needs no such normalisation: RTMMS states these already resolved to codes,
        // and every one of them names a term in this same workbook. Non-numeric entries are skipped defensively
        // — this export has none, but the column is not contractually numeric.
        for (const v of (iEnum < 0 ? '' : cells[iEnum] || '').split('\n')) {
          const value = v.trim()
          if (/^[0-9]+$/.test(value)) term.enumValues.add(Number(value))
        }
      }
    }

    return terms
  } finally {
    rmSync(dir, { recursive: true, force: true })
  }
}

const [source] = process.argv.slice(2)
if (!source) {
  console.error('usage: node scripts/import-mdc-terms.mjs <rtmms_terms_expanded_*.xlsx>')
  process.exit(2)
}

const terms = readTerms(source)
if (terms.size === 0) {
  console.error(`No terms found in ${source} — is this an RTMMS nomenclature export?`)
  process.exit(1)
}

mkdirSync(OUT_DIR, { recursive: true })

// Every reference id in the workbook, so a unit written as `MDC_DIM_MILLI_L` resolves to the code a message
// actually carries. Built after the full read, since a unit may be named before its own term's row is reached.
//
// A reference id may name several terms — 4,033 do — so this is an id-to-*set* index and an ambiguous id fails
// to resolve rather than picking a winner. See lib/mdc-resolution.mjs.
const refIndex = indexReferenceIds(
  [...terms].flatMap(([code, t]) => [...t.refIds].map((refId) => [refId, code])),
)

/**
 * The unit list as codes, or null when any entry cannot be resolved.
 *
 * RTMMS states units three ways in one column: numeric codes (11,796 entries), reference ids (2,079), and raw
 * UCUM strings that name no MDC term at all (3,123 — `dB`, `%`, `{unitless} 1`). A term with even one
 * unresolvable entry gets **no** unit list rather than a partial one: enforcing a partial set would reject the
 * units RTMMS does list, which is the same mistake that keeping a single reference id made.
 *
 * **An ambiguous reference id counts as unresolvable**, so this safeguard now covers it too: 14 terms name a
 * unit through a reference id that identifies several terms, and resolving those by read order put codes from
 * the wrong term into their unit lists.
 */
function unitCodes(uom) {
  const codes = []
  for (const unit of uom) {
    const code = /^[0-9]+$/.test(unit) ? Number(unit) : codeForReferenceId(refIndex, unit)
    if (!code) return null
    codes.push(code)
  }
  return codes.length > 0 ? [...new Set(codes)].sort((a, b) => a - b) : null
}

/**
 * {@link ucumByUnitRef} keyed by the code a message actually carries, rather than by reference id.
 *
 * Resolution goes through the same index and the same ambiguity rule the unit lists use: a reference id naming
 * several terms resolves to nothing, and its spellings are dropped rather than attached to whichever term the
 * row order happened to reach first. A unit left with no spellings — because every one it stated was the
 * placeholder — is omitted, so the absence reads as "no UCUM spelling published" rather than as an empty set the
 * check below would take for "nothing is acceptable".
 */
function ucumByCode() {
  const byCode = new Map()
  for (const [refId, spellings] of ucumByUnitRef) {
    const code = codeForReferenceId(refIndex, refId)
    if (!code) {
      ucumStats.unitsUnresolved++
      continue
    }
    if (spellings.size === 0) {
      ucumStats.unitsEmptiedByLozenge++
      continue
    }

    // A code reached through two reference ids is one unit under two names, so the spellings union rather than
    // one overwriting the other.
    const existing = byCode.get(code)
    if (existing) {
      for (const s of spellings) existing.add(s)
    } else {
      byCode.set(code, new Set(spellings))
    }
  }
  return byCode
}

/**
 * How many terms' two body-site columns disagree once each is reduced to a set of codes.
 *
 * Reported rather than reconciled. The codes are kept either way — they are RTMMS's own resolution — but a
 * disagreement means the reference-id reading is wrong somewhere, and a count that changes in a future export is
 * the signal to look again. Every one of today's 15 is the ambiguity case: `MDC_HEAD_EAR_L` and `MDC_HEAD_EAR_R`
 * each name two terms, so they resolve to no code while the column states 460041 and 460042.
 */
function bodySiteDisagreements() {
  let disagreeing = 0
  for (const t of terms.values()) {
    if (t.bodySites.size === 0 || t.bodySiteRefs.size === 0) continue
    const viaRefs = [...t.bodySiteRefs].map((refId) => codeForReferenceId(refIndex, refId))
    const stated = [...t.bodySites].sort((a, b) => a - b)
    const resolved = [...new Set(viaRefs.filter(Boolean))].sort((a, b) => a - b)
    if (resolved.length !== stated.length || resolved.some((code, i) => code !== stated[i])) {
      disagreeing++
    }
  }
  return disagreeing
}

// Sorted by code so the output is stable: a future re-import diffs only where RTMMS actually changed. `units` is
// omitted rather than emitted empty, so its absence reads as "the nomenclature does not state units for this term".
const unitStats = { resolved: 0, unresolved: 0 }
const ucum = ucumByCode()
const lines = [...terms.entries()]
  .sort((a, b) => a[0] - b[0])
  .map(([code, t]) => {
    const units = unitCodes(t.uom)
    if (t.uom.size > 0) unitStats[units ? 'resolved' : 'unresolved']++
    // Sorted, like every other list here, so a re-import diffs only where RTMMS changed. This one is a set of
    // strings rather than codes, so it sorts by ordinal — the comparison that reads it is exact-match anyway.
    const spellings = ucum.get(code)
    return JSON.stringify({
      code,
      refIds: [...t.refIds].sort(),
      status: t.status,
      ...(units ? { units } : {}),
      ...(spellings ? { ucum: [...spellings].sort() } : {}),
      ...(t.enumValues.size > 0 ? { enumValues: [...t.enumValues].sort((a, b) => a - b) } : {}),
      ...(t.bodySites.size > 0 ? { bodySites: [...t.bodySites].sort((a, b) => a - b) } : {}),
    })
  })
writeFileSync(OUT_TERMS, lines.join('\n') + '\n', 'utf8')

const digest = createHash('sha256').update(readFileSync(source)).digest('hex')
const byStatus = new Map()
for (const t of terms.values()) byStatus.set(t.status, (byStatus.get(t.status) ?? 0) + 1)

writeFileSync(
  OUT_PROVENANCE,
  `# MDC term set — provenance

\`mdc-terms.jsonl\` is **derived data**, not hand-authored. Re-generate it with:

\`\`\`
node app/scripts/import-mdc-terms.mjs standards/nist-rtmms/${source.split(/[\\/]/).pop()}
\`\`\`

**Run it from a shell where \`unzip\` is on PATH** — Git Bash on Windows, where it ships as \`/usr/bin/unzip\`;
PowerShell does not have it and the script exits with \`spawnSync unzip ENOENT\` before writing anything. The
reader shells out rather than taking a dependency, for the reason given at the top of the script.

## Source

The ISO/IEEE 11073 (MDC) nomenclature, obtained from the **Rosetta Terminology Mapping Management System
(RTMMS)** operated by the National Institute of Standards and Technology, which publishes the nomenclature under a
royalty-free agreement with the IEEE Standards Association.

| | |
|---|---|
| Source release | December 2024 |
| Source file | \`standards/nist-rtmms/${source.split(/[\\/]/).pop()}\` |
| SHA-256 of source | \`${digest}\` |
| Terms | ${terms.size} |
| Terms with more than one reference id | ${[...terms.values()].filter((t) => t.refIds.size > 1).length} |
| Cells with a \`(Preferred)\` annotation stripped | ${refIdStats.preferredAnnotationsStripped} |
| Terms with a usable unit list | ${unitStats.resolved} |
| Terms whose units could not be resolved | ${unitStats.unresolved} |
| Units with a UCUM spelling | ${ucum.size} |
| Units whose reference id resolved to no single term | ${ucumStats.unitsUnresolved} |
| Placeholder (\`${NO_UCUM_SPELLING}\`) spellings dropped | ${ucumStats.lozengesDropped} |
| Units left with no spelling once it was dropped | ${ucumStats.unitsEmptiedByLozenge} |
| Rows whose UOM_MDC and UOM_UCUM disagreed in length | ${ucumStats.rowsMisaligned} |
| Terms with an enumerated value set | ${[...terms.values()].filter((t) => t.enumValues.size > 0).length} |
| Terms with a body-site list | ${[...terms.values()].filter((t) => t.bodySites.size > 0).length} |
| Reference ids naming more than one term | ${[...refIndex.values()].filter((c) => c.size > 1).length} |
| Terms whose body-site columns disagree | ${bodySiteDisagreements()} |
| Imported | ${new Date().toISOString().slice(0, 10)} |

RTMMS identifies this release only as **December 2024**; no more precise publication date is published, so the
day component in the file name should not be relied on as one. The SHA-256 above is what actually identifies
which export is in use.

RTMMS publishes new exports **infrequently**, so a release date well in the past does not imply this set is
stale — check whether a newer export exists before assuming it needs refreshing.

## Attribution

Republished courtesy of the National Institute of Standards and Technology.

NIST states that works produced at NIST are generally not subject to copyright protection in the United States
(17 U.S.C. § 105), and grants the public a non-exclusive, perpetual, paid-up, royalty-free, worldwide right to
reprint such works, including in derivative works. See
[NIST's copyright, fair use and licensing statements](https://www.nist.gov/open/copyright-fair-use-and-licensing-statements-srd-data-software-and-technical-series-publications).

## Modification notice

NIST asks that derived works record what was changed. This file set is a **format conversion and subset only** —
no term, code, unit, value or status has been altered. The importer extracts six columns (\`CF_CODE10\`,
\`RefID\`, \`Status\`, \`UOM_MDC\`, \`EnumValCF_CODE10s\`, \`BodySiteCF_CODE10s\`) from every sheet carrying that
header — the ISO/IEEE 11073 partition sheets plus the proposed/withdrawn/deprecated term sheets — and writes them
as JSON Lines sorted by code. A seventh, \`BodySiteRefIDs\`, is read but not kept: it is compared against the
body-site codes and the disagreement count reported above.

Five conversions are worth stating, since none is a straight copy:

- **Cells are located by column reference.** Each cell is placed at the column its \`r\` attribute names, not at
  its position among the cells present, because the workbook writes empty cells self-closing (\`<c r="F6" />\`)
  and a position-counted read shifts every later column left.
- **Reference ids are collected, not chosen.** A code may appear on several rows under different reference ids;
  every one is kept, sorted. Nothing is discarded as a duplicate.
- **A reference id naming more than one term resolves to nothing.** Reference ids are not unique keys — the count
  is in the table above — so resolving one by read order lets the row order in the workbook decide which term a
  unit belongs to. An ambiguous id is treated as unresolvable and handled by the rule below.
- **Units are normalised to codes, or omitted.** The \`UOM_MDC\` column states units both as numeric codes and as
  reference ids; both are resolved to the numeric code. A term with any entry that resolves to neither — including
  one that resolves ambiguously — is emitted **without** a unit list rather than with a partial one, so a partial
  set can never reject a unit the nomenclature does list.
- **Body sites are taken from the resolved column, and the other is used to check it.** \`BodySiteCF_CODE10s\`
  already states each permitted site as a code; \`BodySiteRefIDs\` states the same list as reference ids. The
  codes are kept and the reference ids resolved only to compare the two, with the disagreement count reported
  above. **The literal \`0\` is a placeholder rather than a site** and is dropped from both: most non-empty
  body-site cells contain nothing else, and reading them as data would give those terms a list of \`[0]\` that
  every real site violates.
- **Enumerated values are copied, not normalised.** \`EnumValCF_CODE10s\` already states each permitted value as a
  code, and every one names a term in this same workbook, so the entries are parsed and sorted with no resolution
  step. Non-numeric entries would be skipped; this export has none.

- **UCUM spellings are read as a pairing, and belong to the unit rather than to the term stating it.**
  \`UOM_UCUM\` runs parallel to \`UOM_MDC\`: newlines separate units and entry *i* of one names entry *i* of the
  other, while spaces separate several acceptable spellings of the *one* unit beside them
  (\`MDC_DIM_BEAT_PER_MIN\` is \`{beat}/min {beats}/min 1/min /min\`, often written twice in the cell). Position
  is the only thing joining a spelling to a unit, so a row whose two columns hold different numbers of entries
  is skipped whole rather than zipped as far as the shorter — the count is above. The lozenge \`${NO_UCUM_SPELLING}\`
  is RTMMS's mark for *no UCUM spelling* and is dropped, as the literal \`0\` is dropped from the body sites.
  The spellings are then keyed by the unit's **code**, through the same index and the same ambiguity rule the
  unit lists use.

Columns the workbook also carries (synonyms, and the body-site descriptions, part codes and groups — the last
two being the same sites in another notation and as labels) are not extracted.

\`UNIT_GROUPS\` is not extracted either, and that one is a decision rather than a gap: it names a set of units
that the row's own \`UOM_MDC\` already states in full, so consuming it would restate a constraint
\`MDC-UnitNotListedForMetric\` already enforces. \`docs/reference/design.md\` carries the measurement.

## Status distribution

${[...byStatus.entries()]
  .sort((a, b) => b[1] - a[1])
  .map(([s, n]) => `- ${s}: ${n}`)
  .join('\n')}
`,
  'utf8',
)

console.log(`Wrote ${terms.size} terms to ${OUT_TERMS}`)
