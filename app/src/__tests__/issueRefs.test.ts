import { describe, it, expect } from 'vitest'
import { findIssueRefs } from '../../scripts/lib/issue-refs.mjs'

// The rule this guards: no tracked file cites one of this repository's issues or pull requests by number. The
// project moves to a new public repository without this one's history, and this one is then deleted, so every
// such number ends up pointing at nothing or at an unrelated item. The check itself runs from
// check-issue-refs.mjs; what is unit-tested here is which text it counts as a citation.

const file = (name: string, text: string) => ({ name, text })
const refs = (...files: { name: string; text: string }[]) => findIssueRefs(files, {})

describe('findIssueRefs', () => {
  it('flags a labelled citation anywhere in a file, strings included', () => {
    expect(
      refs(
        file('docs/a.md', 'Measured on PR #50.'),
        file('app/scripts/x.mjs', "throw new Error('landed in the catch-all (PR #47)')"),
        file('src/X.cs', 'var s = "see issue #188";'),
        file('.github/y.yml', '# fixed by pull request #92'),
      ),
    ).toEqual([
      'docs/a.md:1: PR #50',
      'app/scripts/x.mjs:1: PR #47',
      'src/X.cs:1: issue #188',
      '.github/y.yml:1: pull request #92',
    ])
  })

  it("flags a link to one of this repository's issues or pull requests", () => {
    expect(
      refs(file('docs/a.md', 'See https://github.com/EJRyan89/SynapticLens-dev/pull/207 for it.')),
    ).toEqual(['docs/a.md:1: SynapticLens-dev/pull/207'])
  })

  it('flags a bare number in Markdown and in a code comment', () => {
    expect(
      refs(
        file('docs/adr/0016.md', '#133 changed a few hundred lines.'),
        file('tests/T.cs', '    // what #92 fixed on the Receiver'),
        file('app/src/a.ts', '/**\n * The half of #134 the UI could not reach.\n */'),
      ),
    ).toEqual(['docs/adr/0016.md:1: #133', 'tests/T.cs:1: #92', 'app/src/a.ts:2: #134'])
  })

  it('leaves a bare number in code alone, where it is data rather than a citation', () => {
    expect(refs(file('app/src/a.tsx', "const title = 'Open message #12'"))).toEqual([])
  })

  it('passes the forms that only look like a citation', () => {
    expect(
      refs(
        // An HTML entity, as the xlsx reader documents it.
        file('docs/a.md', 'decoding `&amp;` first turns `&amp;#39;` into an apostrophe'),
        // An upstream project's issue, which the move does not touch.
        file('docs/b.md', 'tracked upstream as dotnet/runtime#12345'),
        // A colour.
        file('docs/c.md', 'the light accent is `#374151`, and `#d4e3ff` behind a selection'),
        // A single digit: ordinary content ("message #3"), and below the floor on purpose.
        file('docs/d.md', "DEVA's second message is #3, not #1"),
        // A heading, and a placeholder.
        file('docs/e.md', '# Title\n\nSay `Closes #N` in the pull request.'),
      ),
    ).toEqual([])
  })

  it('reports every citation, not just the first on a line or in a file', () => {
    expect(refs(file('docs/a.md', 'split by PR #27 and PR #29\n\nand #133'))).toEqual([
      'docs/a.md:1: PR #27',
      'docs/a.md:1: PR #29',
      'docs/a.md:3: #133',
    ])
  })

  it('skips an exempt file, and fails an exemption that no longer matches anything', () => {
    const exemptions = {
      'docs/rules.md': 'its fixtures are citations',
      'docs/gone.md': 'a file that no longer cites anything',
    }
    expect(
      findIssueRefs(
        [file('docs/rules.md', 'PR #47'), file('docs/gone.md', 'nothing here')],
        exemptions,
      ),
    ).toEqual([
      'docs/gone.md: exempt from the issue-reference check but cites nothing — remove the exemption',
    ])
  })
})
