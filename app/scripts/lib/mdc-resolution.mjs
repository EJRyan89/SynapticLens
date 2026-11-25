// Turns RTMMS nomenclature cells into MDC codes.
//
// Extracted from import-mdc-terms.mjs for the same reason xlsx-cells.mjs was: that script runs its CLI at top
// level, so a test cannot import it without executing it. What lives here is the part where a cell does not say
// what it appears to say, and both failures are silent — a wrong unit list and a body-site list for a term with
// no sites both look exactly like correct output.

/**
 * Every code each reference id names, from `[refId, code]` pairs across the whole workbook.
 *
 * A **set** per reference id rather than one code, because reference ids are not unique keys: 4,033 of the
 * 2024-12-04 export's 51,406 name more than one term. A last-write-wins map answers with whichever row was read
 * last, which is read order deciding a nomenclature question.
 */
export function indexReferenceIds(pairs) {
  const index = new Map()
  for (const [refId, code] of pairs) {
    if (!index.has(refId)) {
      index.set(refId, new Set())
    }
    index.get(refId).add(code)
  }
  return index
}

/**
 * The one code `refId` names, or **null** when it names none or several.
 *
 * Ambiguity is a failed resolution rather than a choice between candidates. Picking one — lowest, first seen —
 * would be a rule the nomenclature does not state, applied precisely where it cannot be checked. The caller's
 * existing response to a failed resolution is to omit the whole list rather than emit a partial one, which is
 * the conservative direction: no check beats a check against the wrong term's units.
 */
export function codeForReferenceId(index, refId) {
  const codes = index.get(refId)
  return codes?.size === 1 ? [...codes][0] : null
}

/**
 * The body-site codes a `BodySiteCF_CODE10s` cell states: newline-separated, sorted and de-duplicated.
 *
 * **`0` is a placeholder, not a site.** 266 of the export's 425 non-empty body-site cells contain nothing else,
 * which is why the column looked like it covered 424 terms while naming a real site for 159. Reading it as data
 * would give those terms a body-site list of `[0]` and make every real site they carry a violation.
 *
 * Non-numeric entries are skipped defensively — this export has none, but the column is not contractually
 * numeric, and the same guard is already applied to the enumerated-value column.
 */
export function bodySiteCodes(cell) {
  const codes = (cell ?? '')
    .split('\n')
    .map((entry) => entry.trim())
    .filter((entry) => /^[0-9]+$/.test(entry))
    .map(Number)
    .filter((code) => code > 0)
  return [...new Set(codes)].sort((a, b) => a - b)
}
