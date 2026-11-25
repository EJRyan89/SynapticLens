// Ambient types for the plain-ESM dev-script helper (hl7-code-tables.mjs), so its Vitest test type-checks
// without `allowJs`. Same arrangement as hl7-table-rows.d.mts; see that file for why these are declared rather
// than suppressed.

import type { Hl7TableRow } from './hl7-table-rows.d.mts'

/** One range convention HL7 states in place of listing values, with the citation it was sourced from. */
export interface Hl7RangeConvention {
    codes: string[]
    patterns: string[]
    why: string
}

/** One reading of a set of code tables: the values found, and every row refused with the reason. */
export interface Hl7CodeTableReading {
    tables: Map<string, string[]>
    dropped: { owner: string; seq: number; name: string; why: string }[]
}

/** A table's values split into the literals it lists and the ranges it states. */
export interface Hl7ExpandedTable {
    codes: string[]
    patterns: string[]
}

/** One table the two readings do not agree on. */
export interface Hl7TableDisagreement {
    table: string
    missingFromChapter: number
    notInAppendix: string[]
}

/** The codes one table lists that are symbols, with the citation they were sourced from. */
export interface Hl7SymbolCodes {
    codes: string[]
    why: string
}

/** Where Appendix A's table-number, value and description columns sit on a page. */
export interface Hl7AppendixColumns {
    table: number
    value: number
    description: number
}

export declare const RANGE_CONVENTIONS: Map<string, Hl7RangeConvention>
export declare const SYMBOL_CODES: Map<string, Hl7SymbolCodes>
export declare function isCode(value: string): boolean
export declare function readsAsProse(value: string): boolean
export declare function isCommentary(value: string): boolean
export declare function stripAnnotation(value: string): string
export declare function appendixBodyColumns(
    rows: Hl7TableRow[],
    previous?: Hl7AppendixColumns | null,
): Hl7AppendixColumns | null
export declare function readChapterCodeTables(rows: Hl7TableRow[]): Hl7CodeTableReading
export declare function readAppendixCodeTables(rows: Hl7TableRow[]): Hl7CodeTableReading

/** Null where the table states a range this import has not sourced, which drops the table. */
export declare function expandRanges(values: string[]): Hl7ExpandedTable | null
export declare function disagreements(
    chapter: Map<string, string[]>,
    appendix: Map<string, string[]>,
): Hl7TableDisagreement[]
export declare const LOOKS_LIKE_A_RANGE: RegExp
