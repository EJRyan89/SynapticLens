import { describe, it, expect } from 'vitest'
import { findUndeclaredBinaries } from '../../scripts/lib/binary-files.mjs'

// The rule this guards: a tracked file holding a NUL byte is declared `binary` in .gitattributes. Git decides a
// file is binary by finding a NUL, and from then on shows no diff of it and the repository's own text checks skip
// it. The check itself runs from check-binary-files.mjs; what is unit-tested here is which files it reports.

const file = (name: string, text: string, declaredBinary = false) => ({
  name,
  bytes: new TextEncoder().encode(text),
  declaredBinary,
})

describe('findUndeclaredBinaries', () => {
  it('reports a file with a NUL that nothing declares binary, at the offset of its first NUL', () => {
    expect(findUndeclaredBinaries([file('app/x.ts', "const marker = '\0'\n")])).toEqual([
      'app/x.ts: NUL byte at offset 16',
    ])
  })

  it('accepts a NUL in a file declared binary', () => {
    expect(findUndeclaredBinaries([file('app/build/icon.png', '\x89PNG\0\0', true)])).toEqual([])
  })

  it('accepts a file with no NUL, declared or not', () => {
    expect(
      findUndeclaredBinaries([
        file('docs/a.md', 'plain text\n'),
        file('standards/x.hl7', 'MSH|^~\\&|\rPID|1\r'),
        file('odd.bin', 'no nul here', true),
      ]),
    ).toEqual([])
  })

  it('finds a NUL past the first 8000 bytes, where git itself stops looking', () => {
    expect(findUndeclaredBinaries([file('long.md', `${'a'.repeat(9000)}\0`)])).toEqual([
      'long.md: NUL byte at offset 9000',
    ])
  })

  it('lists every offender, in the order given', () => {
    expect(
      findUndeclaredBinaries([
        file('a.ts', '\0'),
        file('b.png', '\0', true),
        file('c.xlsx', 'PK\0'),
      ]),
    ).toEqual(['a.ts: NUL byte at offset 0', 'c.xlsx: NUL byte at offset 2'])
  })
})
