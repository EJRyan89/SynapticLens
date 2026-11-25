import { readFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { describe, it, expect } from 'vitest'
import {
  fieldName,
  KNOWN_SEGMENTS,
  V251_FIELD_NAMES,
  V26_FIELD_NAMES,
} from '../shared/hl7FieldNames.js'

describe('fieldName', () => {
  it('names a field the dictionary covers', () => {
    // The example from the TODO that motivated the dictionary, and the one either side of it — these are the
    // positions the MSH normalization fix makes reachable at all.
    expect(fieldName('V251', 'MSH', 3)).toBe('Sending application')
    expect(fieldName('V251', 'MSH', 4)).toBe('Sending facility')
  })

  it('is case-insensitive on the segment id', () => {
    expect(fieldName('V251', 'msh', 4)).toBe(fieldName('V251', 'MSH', 4))
  })

  it('returns undefined rather than guessing', () => {
    expect(fieldName('V251', 'ZZZ', 1)).toBeUndefined() // segment outside the curated set
    expect(fieldName('V251', 'MSH', 999)).toBeUndefined() // field outside the curated set
  })

  it('captions v2.6, including the positions v2.6 adds', () => {
    // Names shared with v2.5 were checked against the v2.6 chapters rather than assumed, which is what makes
    // deriving the v2.6 table from the v2.5 one honest.
    expect(fieldName('V26', 'MSH', 4)).toBe('Sending facility')
    expect(fieldName('V26', 'MSH', 22)).toBe('Sending responsible organization')
    expect(fieldName('V26', 'OBX', 20)).toBe('Observation site')
    expect(fieldName('V26', 'MSA', 7)).toBe('Message waiting number')
  })

  it('does not caption v2.6 positions under v2.5, where the fields do not exist or are reserved', () => {
    // The versions must not bleed into each other, and they do it for two different reasons: MSH genuinely
    // ends at 21 in v2.5.1, while OBX-20 *is* defined there — as "Reserved for harmonization with V2.6",
    // which is a position with nothing to caption rather than an absent one.
    expect(fieldName('V251', 'MSH', 22)).toBeUndefined()
    expect(fieldName('V251', 'OBX', 20)).toBeUndefined()
    expect(fieldName('V251', 'MSA', 7)).toBeUndefined()
  })

  it('captions a withdrawn position in no edition', () => {
    // MSA-5 is withdrawn in v2.5.1 *and* v2.6. It was captioned under v2.6 until the imported attribute
    // tables were consulted, on the belief that the later edition reinstated it.
    expect(fieldName('V251', 'MSA', 5)).toBeUndefined()
    expect(fieldName('V26', 'MSA', 5)).toBeUndefined()
  })

  it('captions a segment v2.6 introduces outright, under v2.6 only', () => {
    // UAC has no v2.5.1 entry to merge onto. Deriving the v2.6 table from v2.5.1's keys would drop it while
    // every shape check still passed, so this is the case that pins the merge to the union of both key sets.
    expect(fieldName('V26', 'UAC', 1)).toBe('User authentication credential type code')
    expect(fieldName('V251', 'UAC', 1)).toBeUndefined()
  })
})

/**
 * A segment's published attribute table, as the backend's imported resources hold it. Only the three
 * attributes these gates reason over are named here.
 */
interface ImportedSegment {
  id: string
  fields: { seq: number; opt: string; name: string }[]
}

/**
 * The imported attribute tables for one edition, keyed segment id → position → definition.
 *
 * These resources are what the *backend* validator reasons over, produced by `import-hl7-tables.mjs` from the
 * published standard. Reading them here is what makes the gates below non-tautological: the dictionary is
 * checked against an independently sourced statement of what each edition defines, not against itself.
 *
 * **They are the importer's output, not the standard**, so an importer defect would become something these
 * gates protect rather than catch — worth stating, because these are the only gates over this file. What that
 * costs is bounded: a position the import dropped is one these gates never ask for a caption for. What it
 * does *not* reach is the caption text, which is written rather than copied — v2.5.1's `ERR-10` arrives here
 * as `Override Ty ep`, a text-layer artefact, and is captioned "Override type".
 */
function importedSegments(
  edition: 'v251' | 'v26',
): Map<string, Map<number, { opt: string; name: string }>> {
  // Built with join rather than `new URL(…, import.meta.url)`: Vite rewrites that form into an asset import
  // and then refuses it, the resource being outside the served root.
  const resources = join(
    dirname(fileURLToPath(import.meta.url)),
    '..',
    '..',
    '..',
    'src',
    'SynapticLens.Hl7.Core',
    'Resources',
  )
  const byId = new Map<string, Map<number, { opt: string; name: string }>>()
  for (const line of readFileSync(join(resources, `hl7-${edition}-segments.jsonl`), 'utf8').split(
    '\n',
  )) {
    if (!line.trim()) continue
    const segment = JSON.parse(line) as ImportedSegment
    byId.set(segment.id, new Map(segment.fields.map((f) => [f.seq, { opt: f.opt, name: f.name }])))
  }
  return byId
}

/**
 * Whether a position has nothing to caption: **withdrawn** from the edition, or **reserved** in it against a
 * later one. Both are positions the standard defines and deliberately leaves without meaning, so a caption
 * would be inventing one — v2.5.1's `MSA-5` and `OBX-20`–`22` respectively.
 */
function hasNothingToCaption(field: { opt: string; name: string }): boolean {
  return field.opt === 'W' || /^Reserved\b/i.test(field.name)
}

describe.each([
  ['v2.5.1', V251_FIELD_NAMES],
  ['v2.6', V26_FIELD_NAMES],
] as const)('the %s dictionary is well formed', (_label, TABLE) => {
  // These guard the *shape* — an entry that could never be looked up would otherwise sit silently dead rather
  // than failing. (Same idea as the conformance suite's requirement-id shape rule: the data can't prove itself
  // true, but it can prove itself reachable.) v2.6 is derived from v2.5.1, so these also catch a malformed key
  // in the v2.6 additions.

  it('only names segments the toolbox actually knows', () => {
    for (const segment of Object.keys(TABLE)) {
      expect(KNOWN_SEGMENTS).toContain(segment)
    }
  })

  it('keys every field on a positive integer position', () => {
    for (const [segment, fields] of Object.entries(TABLE)) {
      for (const position of Object.keys(fields)) {
        const n = Number(position)
        expect(Number.isInteger(n), `${segment}.${position} is not an integer`).toBe(true)
        expect(n, `${segment}.${position} is not a positive field number`).toBeGreaterThan(0)
      }
    }
  })

  it('gives every field a non-empty, human-readable name', () => {
    for (const [segment, fields] of Object.entries(TABLE)) {
      for (const [position, name] of Object.entries(fields)) {
        expect(name.trim(), `${segment}.${position} has a blank name`).not.toBe('')
        // Names are prose labels, not code identifiers — the viewer shows them to people.
        expect(name, `${segment}.${position} looks like a code name`).not.toMatch(/[_()]/)
      }
    }
  })
})

describe.each([
  ['v2.5.1', 'v251', V251_FIELD_NAMES],
  ['v2.6', 'v26', V26_FIELD_NAMES],
] as const)('the %s dictionary agrees with the imported standard', (_label, edition, TABLE) => {
  // The gates above prove the table is reachable; these prove it is *true to the edition it claims*, by
  // reading the same resources the backend validator does. Three things were only stated in prose before,
  // and each had already been got wrong once: coverage was a partial subset with no way to see the gaps,
  // OBX-23 to 25 were filed as v2.6 additions though v2.5.1 defines them, and the paraphrase rule that carries
  // the licence consequence was a comment.

  const imported = importedSegments(edition)

  it('captions no position the edition does not define', () => {
    for (const [segment, fields] of Object.entries(TABLE)) {
      const defined = imported.get(segment)
      expect(
        defined,
        `${segment} is captioned but absent from the ${_label} resource`,
      ).toBeDefined()
      for (const position of Object.keys(fields)) {
        expect(
          defined?.has(Number(position)),
          `${segment}.${position} is captioned but ${_label} does not define it`,
        ).toBe(true)
      }
    }
  })

  it('excludes exactly the positions that have nothing to caption', () => {
    // Two of the gates below stand on `hasNothingToCaption`, and both go *vacuous* if it over-reports: a
    // predicate stuck at true excludes everything, so nothing is left to be wrongly captioned and nothing is
    // left to be missing. This pins what it actually selects against literals, so the predicate cannot
    // quietly stop discriminating. v2.5.1 reserves OBX-20 to 22 against v2.6 and v2.6 names them; MSA-5 is
    // withdrawn from both.
    const excluded: string[] = []
    for (const segment of KNOWN_SEGMENTS) {
      for (const [position, definition] of imported.get(segment) ?? new Map()) {
        if (hasNothingToCaption(definition)) excluded.push(`${segment}.${position}`)
      }
    }
    expect(excluded.sort()).toEqual(
      edition === 'v251' ? ['MSA.5', 'OBX.20', 'OBX.21', 'OBX.22'] : ['MSA.5'],
    )
  })

  it('captions no withdrawn or reserved position', () => {
    for (const [segment, fields] of Object.entries(TABLE)) {
      for (const position of Object.keys(fields)) {
        const definition = imported.get(segment)?.get(Number(position))
        if (!definition) continue // the gate above owns that failure
        expect(
          hasNothingToCaption(definition),
          `${segment}.${position} is ${definition.opt === 'W' ? 'withdrawn' : 'reserved'} in ${_label} and must not be captioned`,
        ).toBe(false)
      }
    }
  })

  it('leaves no gaps inside a segment it names', () => {
    // "The positions that carry meaning today" is unmeasurable and drifts. Naming a segment is a commitment to
    // all of it, which is a rule a test can hold.
    for (const [segment, fields] of Object.entries(TABLE)) {
      const captionable = [...(imported.get(segment) ?? new Map())]
        .filter(([, definition]) => !hasNothingToCaption(definition))
        .map(([position]) => position)
      const missing = captionable.filter((position) => !(position in fields))
      expect(missing, `${segment} is captioned but ${_label} positions ${missing} are not`).toEqual(
        [],
      )
    }
  })

  it("captions in the app's own voice rather than transcribing the attribute table", () => {
    // HL7's no-cost licence permits implementing but not *incorporating* its material, so a caption must be a
    // written label and not a copied column. The published element names are Title Case ("Charge Price
    // Indicator"); a caption is sentence case ("Charge price indicator"), so an interior capitalised word is
    // the signature of a paste. All-caps tokens are exempt — "Alternate visit ID", "HL7 error code" — and a
    // single-word caption identical to the published name ("Race", "Units") is fine, because there is no
    // honest paraphrase of a single common noun and a "never identical" rule would forbid the right answer.
    for (const [segment, fields] of Object.entries(TABLE)) {
      for (const [position, name] of Object.entries(fields)) {
        const titleCased = name
          .split(/[ -]/)
          .slice(1)
          .filter((word) => /^[A-Z][a-z]/.test(word))
        expect(
          titleCased,
          `${segment}.${position} "${name}" reads as a transcription, not a written caption`,
        ).toEqual([])
      }
    }
  })
})
