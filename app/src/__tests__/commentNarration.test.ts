import { describe, it, expect } from 'vitest'
import { commentLines, findNarration } from '../../scripts/lib/comment-narration.mjs'

const check = (name: string, text: string) => findNarration([{ name, text }], {})

describe('findNarration', () => {
  it('flags "used to" in a line comment', () => {
    expect(check('a.cs', 'int x; // this used to throw\n')).toEqual(['a.cs:1: "used to"'])
  })

  it('flags "previously" in a doc comment', () => {
    expect(check('a.cs', '/// <summary>\n/// Previously untested.\n')).toEqual([
      'a.cs:2: "previously"',
    ])
  })

  it('allows "used to" after a form of be or get, which means use', () => {
    expect(
      check('a.ts', '// the token is used to authenticate\n// it is only used to sign\n'),
    ).toEqual([])
    expect(check('a.ts', '// callers get used to it\n')).toEqual([])
  })

  it('allows a hyphenated "previously", which describes state', () => {
    expect(check('a.ts', '// a previously-saved ratio is ignored\n')).toEqual([])
  })

  it('catches a phrase wrapped across two comment lines, on the line it starts', () => {
    expect(check('a.cs', '// the receiver used\n// to report Listening first\n')).toEqual([
      'a.cs:1: "used to"',
    ])
  })

  it('does not join comments that code separates', () => {
    expect(check('a.cs', '// the receiver used\nint x;\n// to report Listening first\n')).toEqual(
      [],
    )
  })

  it('reads block comments, including JSX ones', () => {
    expect(check('a.tsx', '/**\n * Rendering used to\n * block.\n */\n')).toEqual([
      'a.tsx:2: "used to"',
    ])
    expect(check('a.tsx', '<div>{/* previously empty */}</div>\n')).toEqual([
      'a.tsx:1: "previously"',
    ])
  })

  it('reads hash comments in PowerShell and YAML, but not C# or #region', () => {
    expect(check('a.ps1', 'Invoke-Step # this used to hang\n')).toEqual(['a.ps1:1: "used to"'])
    expect(check('a.yml', 'on: push\n  # previously manual\n')).toEqual(['a.yml:2: "previously"'])
    expect(commentLines('a.ps1', '#region Used to group')).toEqual([])
  })

  it('allows a phrase that is mentioned rather than used, in quotes or a code span', () => {
    expect(check('a.mjs', '// the rule bans "used to" and `previously`\n')).toEqual([])
  })

  it('ignores code, strings outside comments and unscanned file types', () => {
    expect(check('a.cs', 'string s = "previously";\n')).toEqual([])
    expect(check('a.md', '<!-- previously -->\nThis used to be here.\n')).toEqual([])
  })

  it('skips an exempt file', () => {
    expect(
      findNarration([{ name: 'x.cs', text: '// used to\n' }], { 'x.cs': 'states the rule' }),
    ).toEqual([])
  })
})
