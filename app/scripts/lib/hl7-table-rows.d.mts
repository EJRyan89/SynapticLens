// Ambient types for the plain-ESM dev-script helper (hl7-table-rows.mjs), so its Vitest test type-checks
// without `allowJs`. Same arrangement as xlsx-cells.d.mts, and it exists so the test needs no local
// suppression. In-source suppressions are banned (see coding-guidelines.md, Bypasses), so the types are
// declared instead.

/** One run of text from the PDF, with the horizontal span pdfjs reported for it. */
export interface Hl7TableCell {
    x: number
    end: number
    text: string
}

/** One line of a table: its cells left to right, the page it came from, and the joined text. */
export interface Hl7TableRow {
    y: number
    page: number
    cells: Hl7TableCell[]
    text: string
}

export declare function rowsOf(textContent: unknown, page: number): Hl7TableRow[]
export declare function joinCells(cells: Hl7TableCell[]): string
export declare function coalesce(cells: Hl7TableCell[]): Hl7TableCell[]
export declare function canonicalHeader(text: string): string
export declare function columnsOf(
    row: Hl7TableRow,
    required: string[],
    optional: string[],
): Map<string, number> | null
export declare function isPageFurniture(text: string): boolean

/**
 * The left margin of one page's body, or null where the page has no body rows. HL7 mirrors its margins, so this
 * is what lets a table crossing a page break keep its columns.
 */
export declare function pageMargin(rows: Hl7TableRow[]): number | null
