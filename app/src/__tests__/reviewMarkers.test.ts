import { describe, it, expect } from 'vitest'
import { findReviewMarkers } from '../../scripts/lib/review-markers.mjs'

// The rule this guards: no document carries a hand-written review date. Seventeen documents opened with one, and
// each had grown into a changelog of its file and conflicted with every other change to it. The check itself is
// check 5 of check-doc-refs.mjs, which walks the Markdown; what is unit-tested here is the decision about a line.

describe('findReviewMarkers', () => {
  it('fails the italic marker at the top of a document, naming the file and the line', () => {
    const failures = findReviewMarkers(
      'docs/reference/design.md',
      '# Design\n\n_Last reviewed: 2026-10-07 — rows for this and that._\n',
    )

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('docs/reference/design.md:3')
  })

  it('fails the marker wherever it appears, in any case, and reports every line', () => {
    const failures = findReviewMarkers(
      'docs/README.md',
      'Intro.\n\nEach doc carries a `_Last reviewed_` line.\n\n_last Reviewed 2026-09-11_\n',
    )

    expect(failures).toHaveLength(2)
    expect(failures[0]).toContain('docs/README.md:3')
    expect(failures[1]).toContain('docs/README.md:5')
  })

  it('counts lines the same way under CRLF endings', () => {
    const failures = findReviewMarkers(
      'README.md',
      '# Title\r\n\r\n_Last reviewed: 2026-10-07._\r\n',
    )

    expect(failures[0]).toContain('README.md:3')
  })

  // A document that has to state the rule names the line without its leading underscore, which is what the
  // pattern keys on, so the rule can be written down without tripping its own gate.
  it('passes prose that names the rule without the marker itself', () => {
    const failures = findReviewMarkers(
      'docs/README.md',
      'No document carries a review date: a hand-written *Last reviewed* line is no evidence.\n',
    )

    expect(failures).toEqual([])
  })
})
