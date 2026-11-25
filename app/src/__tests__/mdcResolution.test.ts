import { describe, it, expect } from 'vitest'
import {
  indexReferenceIds,
  codeForReferenceId,
  bodySiteCodes,
} from '../../scripts/lib/mdc-resolution.mjs'

// RTMMS states one fact several ways, and both of these turn a cell into codes. The failures they guard are
// silent: a reference id resolved to the wrong term produces a plausible unit list, and a placeholder read as a
// site produces a body-site list for a term that has none.

describe('codeForReferenceId', () => {
  it('resolves a reference id that names exactly one code', () => {
    const index = indexReferenceIds([
      ['MDC_DIM_MILLI_L', 263762],
      ['MDC_DIM_X_G', 263872],
    ])

    expect(codeForReferenceId(index, 'MDC_DIM_MILLI_L')).toBe(263762)
  })

  it('refuses a reference id that names more than one code', () => {
    // 4,033 of the export's 51,406 reference ids do this. A last-write-wins map answers with whichever row was
    // read last, which is a coin toss dressed as a resolution — MDC_HEAD_EAR_L is 460041 or 460273 by read order.
    const index = indexReferenceIds([
      ['MDC_HEAD_EAR_L', 460041],
      ['MDC_HEAD_EAR_L', 460273],
    ])

    expect(codeForReferenceId(index, 'MDC_HEAD_EAR_L')).toBeNull()
  })

  it('refuses a reference id the workbook never defines', () => {
    expect(codeForReferenceId(indexReferenceIds([]), 'MDC_NOT_A_TERM')).toBeNull()
  })

  it('keeps a code that is repeated under the same reference id', () => {
    // The same pairing on two rows is a duplicate, not an ambiguity.
    const index = indexReferenceIds([
      ['MDC_DIM_MILLI_L', 263762],
      ['MDC_DIM_MILLI_L', 263762],
    ])

    expect(codeForReferenceId(index, 'MDC_DIM_MILLI_L')).toBe(263762)
  })
})

describe('bodySiteCodes', () => {
  it('reads a newline-separated list of codes', () => {
    expect(bodySiteCodes('460800\n460801\n460809')).toEqual([460800, 460801, 460809])
  })

  it('drops the 0 placeholder, which is not a site', () => {
    // 266 of the export's 425 body-site cells contain nothing but this. Counting them as data is what made the
    // column look like it covered 424 terms when it names a real site for 159.
    expect(bodySiteCodes('0')).toEqual([])
    expect(bodySiteCodes('0\n460800\n0')).toEqual([460800])
  })

  it('sorts and de-duplicates so a re-import diffs only where RTMMS changed', () => {
    expect(bodySiteCodes('460809\n460800\n460809')).toEqual([460800, 460809])
  })

  it('reads an empty or absent cell as no sites', () => {
    expect(bodySiteCodes('')).toEqual([])
    expect(bodySiteCodes(undefined)).toEqual([])
  })

  it('skips a non-numeric entry rather than trusting it', () => {
    // The column is not contractually numeric; this export has no such entry, and one appearing later should be
    // left out rather than crash or be coerced.
    expect(bodySiteCodes('460800\nMDC_HEAD_EAR_L')).toEqual([460800])
  })
})
