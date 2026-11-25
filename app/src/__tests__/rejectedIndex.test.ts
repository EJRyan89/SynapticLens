import { describe, it, expect } from 'vitest'
import { findRejectedIndexDrift, parseRejectedIndex } from '../../scripts/lib/rejected-index.mjs'

// The index decays by its source being rewritten while the row keeps describing the old argument, and that is
// invisible: both documents still read fine on their own. The anchor is what turns it into a string search.

const HEADER = [
  '| Alternative | Why it stays rejected | Argued in | Anchor |',
  '|---|---|---|---|',
].join('\n')

const index = (...rows: string[]) => [HEADER, ...rows].join('\n') + '\n'

const row = (alternative: string, source: string, anchor: string) =>
  `| ${alternative} | because | \`${source}\` | \`${anchor}\` |`

describe('parseRejectedIndex', () => {
  it('reads the rows and skips the header and separator', () => {
    const rows = parseRejectedIndex(index(row('Do it the other way', 'docs/x.md', 'the phrase')))
    expect(rows).toHaveLength(1)
    expect(rows[0].alternative).toBe('Do it the other way')
    expect(rows[0].source).toBe('docs/x.md')
    expect(rows[0].anchor).toBe('the phrase')
  })

  it('reports the line a row sits on, so a failure says where to look', () => {
    const rows = parseRejectedIndex(
      index(row('First', 'docs/x.md', 'one'), row('Second', 'docs/x.md', 'two')),
    )
    expect(rows.map((r) => r.line)).toEqual([3, 4])
  })

  it('ignores prose above the table', () => {
    const text = [
      '# Title',
      '',
      'Some prose with | a pipe in it that is not a row.',
      '',
      HEADER,
    ].join('\n')
    expect(parseRejectedIndex(text)).toEqual([])
  })
})

describe('findRejectedIndexDrift', () => {
  it('passes when every anchor is still in its source', () => {
    const failures = findRejectedIndexDrift({
      indexText: index(row('Do it the other way', 'docs/x.md', 'the phrase')),
      sources: { 'docs/x.md': 'A paragraph containing the phrase, arguing at length.' },
    })
    expect(failures).toEqual([])
  })

  it('fails when the source no longer contains the anchor', () => {
    const failures = findRejectedIndexDrift({
      indexText: index(row('Do it the other way', 'docs/x.md', 'the phrase')),
      sources: { 'docs/x.md': 'The argument was rewritten and says something else now.' },
    })
    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('no longer contains it')
  })

  it('fails when the source is missing entirely', () => {
    const failures = findRejectedIndexDrift({
      indexText: index(row('Do it the other way', 'docs/gone.md', 'the phrase')),
      sources: { 'docs/gone.md': null },
    })
    expect(failures[0]).toContain('which does not exist')
  })

  // An empty index passes every per-row rule vacuously, which is the shape of a check that cannot fail —
  // `Assert-DiffMutantsWereSelected` exists for the same reason on the mutation group.
  it('fails on an index with no rows at all', () => {
    const failures = findRejectedIndexDrift({ indexText: HEADER + '\n', sources: {} })
    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('nothing is being kept honest')
  })

  it('fails a row whose anchor cell is empty rather than accepting it', () => {
    const failures = findRejectedIndexDrift({
      indexText: index('| Do it the other way | because | `docs/x.md` |  |'),
      sources: { 'docs/x.md': 'anything' },
    })
    expect(failures[0]).toContain('no anchor phrase')
  })
})
