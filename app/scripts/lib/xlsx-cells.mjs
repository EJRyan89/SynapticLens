// Reads the cells of one `<row>` from an OOXML (.xlsx) worksheet.
//
// Extracted from import-mdc-terms.mjs so it can be unit-tested: that script runs its CLI at top level, so a test
// cannot import it without executing it.

/** Zero-based column index for a spreadsheet column name: `A`→0, `Z`→25, `AA`→26. */
function columnIndex(name) {
  let index = 0
  for (const ch of name) {
    index = index * 26 + (ch.charCodeAt(0) - 64)
  }
  return index - 1
}

/**
 * One cell's text with its XML entities resolved.
 *
 * **Numeric character references are decoded as well as the five named ones**, and they are not hypothetical: the
 * RTMMS export writes the apostrophe in a UCUM code as `&#39;`, so `[arb&#39;U]` reached the term set verbatim in
 * 112 of the 443 units carrying a UCUM spelling. That is a value no message will ever match — the code is
 * `[arb'U]` — which turned an agreement check into a false finding rather than a silent gap.
 *
 * `&amp;` is resolved **last**, after every other form. Doing it first would turn a literal `&amp;#39;` — the
 * escaping of the text `&#39;` — into `&#39;` and then into an apostrophe, inventing a character the cell never
 * held. The named replacements run before it for the same reason.
 */
function decode(raw) {
  return raw
    .replaceAll('&lt;', '<')
    .replaceAll('&gt;', '>')
    .replaceAll('&quot;', '"')
    .replaceAll('&apos;', "'")
    .replace(/&#(\d+);/g, (_, code) => String.fromCodePoint(Number(code)))
    .replace(/&#x([0-9a-fA-F]+);/g, (_, code) => String.fromCodePoint(Number.parseInt(code, 16)))
    .replaceAll('&amp;', '&')
}

/**
 * Cells of one `<row>`, indexed by their true column, reading both inline strings and plain values.
 *
 * Each cell is placed at the column its `r="<COL><row>"` attribute names rather than at its position among the
 * cells present. That matters because a writer may express an empty cell as `<c r="F6" s="4" />` (self-closing)
 * or omit it entirely; counting only the cells that have a closing tag shifts every later column left. The RTMMS
 * nomenclature export does exactly this on 54,729 of its 55,528 term rows, which silently cost 624 terms their
 * unit list before this was fixed.
 */
export function cellsOf(rowXml) {
  const cells = []
  for (const match of rowXml.matchAll(/<c\s([^>]*?)(?:\/>|>([\s\S]*?)<\/c>)/g)) {
    const ref = /r="([A-Z]+)\d+"/.exec(match[1])
    if (!ref) {
      continue
    }

    const body = match[2] ?? ''
    const inline = /<t[^>]*>([\s\S]*?)<\/t>/.exec(body)
    const value = /<v>([\s\S]*?)<\/v>/.exec(body)
    cells[columnIndex(ref[1])] = decode(inline ? inline[1] : value ? value[1] : '')
  }
  // Gaps (columns the row never mentions) read as empty, so indexing by header position stays honest.
  return Array.from(cells, (cell) => cell ?? '')
}
