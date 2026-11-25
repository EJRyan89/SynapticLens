import { describe, it, expect } from 'vitest'
import { escapeName } from '../shared/hl7EscapeNames.js'

describe('escapeName', () => {
  it('names the fixed single-character escapes', () => {
    // HL7 v2.6 §2.7.1. Asserting the *pairing* rather than "returns something": the five separator escapes are
    // the ones an operator most needs told apart, and a table keyed one row out still answers every call.
    expect(escapeName('H')).toBe('Start of highlighted text')
    expect(escapeName('N')).toBe('End of highlighted text')
    expect(escapeName('F')).toBe('Escaped field separator')
    expect(escapeName('S')).toBe('Escaped component separator')
    expect(escapeName('T')).toBe('Escaped subcomponent separator')
    expect(escapeName('R')).toBe('Escaped repetition separator')
    expect(escapeName('E')).toBe('Escaped escape character')
  })

  it('names the forms that carry a payload', () => {
    // §2.7.1's \Xdddd...\ and \Zdddd...\, and §2.7.2's two character-set switches. The payload varies, so the
    // name comes from the leading letter and the rest is data.
    expect(escapeName('X0D0A')).toBe('Hexadecimal data')
    expect(escapeName('Zlocal')).toBe('Site-defined escape')
    expect(escapeName('C2842')).toBe('Single-byte character set switch')
    expect(escapeName('M2442')).toBe('Multi-byte character set switch')
  })

  it('reads a payload form with no payload as unknown', () => {
    // A bare `\X\` carries no hexadecimal data, so it is not the sequence §2.7.1 defines. Naming it anyway
    // would caption a malformed sequence as a well-formed one.
    expect(escapeName('X')).toBeNull()
    expect(escapeName('Z')).toBeNull()
  })

  it('names the formatting commands, with or without their argument', () => {
    // §2.7.6. The count is an argument, not part of the command — the standard's own example carries `\.ti-4\`
    // and `\.in +4\` in one field, so both spellings have to land on the same name.
    expect(escapeName('.br')).toBe('Line break')
    expect(escapeName('.sp')).toBe('Vertical space')
    expect(escapeName('.sp 2')).toBe('Vertical space')
    expect(escapeName('.ti-4')).toBe('Temporary indent')
    expect(escapeName('.in +4')).toBe('Indent')
    expect(escapeName('.fi')).toBe('Word wrap on')
    expect(escapeName('.nf')).toBe('Word wrap off')
    expect(escapeName('.sk 3')).toBe('Skip spaces')
    expect(escapeName('.ce')).toBe('Centre the next line')
  })

  it('stays silent about a sequence it has no name for', () => {
    // The same silence `fieldName` keeps for an uncaptioned position: an unknown sequence gets no name
    // rather than an invented one. `\Q9\` is not defined by any edition, and `.zz` is not a formatting command.
    expect(escapeName('Q9')).toBeNull()
    expect(escapeName('.zz')).toBeNull()
    expect(escapeName('')).toBeNull()
    expect(escapeName('br')).toBeNull() // a formatting command without its leading '.'
  })

  it('does not treat a lowercase single-character code as its uppercase form', () => {
    // The codes are defined uppercase. Accepting `\f\` would name a sequence the standard does not define, and
    // silence is the honest answer for text that is not what it resembles.
    expect(escapeName('f')).toBeNull()
    expect(escapeName('h')).toBeNull()
  })

  it("names in the app's own voice rather than transcribing the standard", () => {
    // The same licence rule hl7FieldNames.test.ts enforces, for the same reason: HL7's no-cost licence permits
    // implementing its material but not incorporating it, so these must be written labels. An interior
    // capitalised word is the signature of a paste — the standard's own wording for `\Z\` is Title Case in the
    // section heading sense, and a caption is sentence case.
    const bodies = [
      'H',
      'N',
      'F',
      'S',
      'T',
      'R',
      'E',
      'X0D0A',
      'Zlocal',
      'C2842',
      'M2442',
      '.br',
      '.sp',
      '.fi',
      '.nf',
      '.in',
      '.ti',
      '.sk',
      '.ce',
    ]

    for (const body of bodies) {
      const name = escapeName(body)
      expect(name, `\\${body}\\ has no name`).not.toBeNull()

      const titleCased = name!
        .split(/[ -]/)
        .slice(1)
        .filter((word) => /^[A-Z][a-z]/.test(word))
      expect(titleCased, `"${name}" reads as a transcription, not a written caption`).toEqual([])
    }
  })
})
