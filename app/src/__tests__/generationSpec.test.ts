import { describe, it, expect } from 'vitest'
import {
  buildGenerationSpec,
  carriedRepeats,
  groupWarningsByPath,
  valuesOf,
  type GenerationForm,
  type SubstitutionRow,
} from '../generator/generationSpec.js'

// The Generator form's rules for what reaches `POST /api/generate`, without the form. `GeneratorWorkspace.test.tsx`
// drives the same rules through the UI; this pins each one directly, so a regression names the rule it broke
// rather than a click sequence. Expectations are literals, never the module's own constants.

const STANDARD = {
  version: 'V26',
  profiles: [{ profileId: 'pcd-dec' }],
} as GenerationForm['standard']

const form = (overrides: Partial<GenerationForm> = {}): GenerationForm => ({
  msgType: 'ORU^R01',
  standard: STANDARD,
  count: 5,
  intervalMs: 1000,
  content: {},
  birthDate: '',
  sex: '',
  subs: [],
  segments: [],
  optionalSegs: [],
  offered: [],
  repeatable: [],
  instanceCounts: {},
  ...overrides,
})

const row = (path: string, text: string, mode: SubstitutionRow['mode'] = 'Uniform') => ({
  id: path,
  path,
  mode,
  text,
})

describe('valuesOf', () => {
  it('takes one value per line, trimmed, and drops blank lines', () => {
    expect(valuesOf(row('PV1-3', '  ROOM_A \n\n ROOM_B\n   \n'))).toEqual(['ROOM_A', 'ROOM_B'])
  })

  it('keeps a comma inside a value, since a comma is not the separator', () => {
    expect(valuesOf(row('PID-5', 'Doe, Jane'))).toEqual(['Doe, Jane'])
  })
})

describe('groupWarningsByPath', () => {
  it('reports each path once, with the first detail and how many messages it missed', () => {
    const warnings = [
      { path: 'ZZZ-1', detail: 'no such segment' },
      { path: 'PV1-99', detail: 'past the end' },
      { path: 'ZZZ-1', detail: 'no such segment' },
      { path: 'ZZZ-1', detail: 'no such segment' },
    ]

    expect(groupWarningsByPath(warnings)).toEqual([
      { path: 'ZZZ-1', detail: 'no such segment', count: 3 },
      { path: 'PV1-99', detail: 'past the end', count: 1 },
    ])
  })
})

describe('buildGenerationSpec', () => {
  it('sends the type, target, count and spacing, and nothing the user left alone', () => {
    expect(buildGenerationSpec(form())).toEqual({
      msgType: 'ORU^R01',
      standard: STANDARD,
      count: 5,
      intervalMs: 1000,
      fields: [],
      optionalSegments: [],
      localSegments: [],
      instances: [],
    })
  })

  it('asks for one message rather than an empty set when the count is below one', () => {
    expect(buildGenerationSpec(form({ count: 0 })).count).toBe(1)
    expect(buildGenerationSpec(form({ count: -3 })).count).toBe(1)
  })

  it('sends no spacing as zero, not as a default', () => {
    expect(buildGenerationSpec(form({ intervalMs: 0 })).intervalMs).toBe(0)
  })

  it('omits a blank content field, so the backend default applies, and trims a filled one', () => {
    const spec = buildGenerationSpec(
      form({
        content: { sendingApplication: '  MONITOR ', sendingFacility: '   ', patientCity: 'Leeds' },
      }),
    )

    expect(spec.sendingApplication).toBe('MONITOR')
    expect(spec.patientCity).toBe('Leeds')
    expect(spec).not.toHaveProperty('sendingFacility')
  })

  it('omits an unset birth date and sex rather than sending them empty', () => {
    const unset = buildGenerationSpec(form())
    expect(unset).not.toHaveProperty('patientBirthDate')
    expect(unset).not.toHaveProperty('patientSex')

    const set = buildGenerationSpec(form({ birthDate: '1980-02-29', sex: 'Female' }))
    expect(set.patientBirthDate).toBe('1980-02-29')
    expect(set.patientSex).toBe('Female')
  })

  it('drops a field row with no path, but keeps one whose value is deliberately empty', () => {
    const spec = buildGenerationSpec(
      form({ subs: [row('   ', 'ignored'), row(' PID-8 ', ''), row('PV1-3', 'A\nB', 'Cycle')] }),
    )

    expect(spec.fields).toEqual([
      { path: 'PID-8', mode: 'Uniform', values: [] },
      { path: 'PV1-3', mode: 'Cycle', values: ['A', 'B'] },
    ])
  })

  it('sends local segments trimmed and in order, drops a blank one, and never corrects the case', () => {
    const spec = buildGenerationSpec(
      form({
        segments: [
          { id: '1', segmentId: ' ZBE ', count: 1 },
          { id: '2', segmentId: '  ', count: 1 },
          { id: '3', segmentId: 'zxt', count: 1 },
        ],
      }),
    )

    expect(spec.localSegments).toEqual(['ZBE', 'zxt'])
  })

  it('sends only ticked segments the current offer contains, in the offer order', () => {
    const spec = buildGenerationSpec(
      form({ offered: ['NK1', 'PV1', 'TQ1'], optionalSegs: ['TQ1', 'ROL', 'NK1'] }),
    )

    expect(spec.optionalSegments).toEqual(['NK1', 'TQ1'])
  })

  it('asks for more instances only of a repeatable segment the message carries, and only above one', () => {
    const spec = buildGenerationSpec(
      form({
        offered: ['NK1', 'TQ1'],
        optionalSegs: ['NK1'],
        repeatable: [
          { segment: 'NK1', maxInstances: 3 },
          { segment: 'OBX', maxInstances: null },
          { segment: 'TQ1', maxInstances: null },
        ],
        // TQ1 is not ticked and ZZZ is not repeatable at all, so neither asks for anything.
        instanceCounts: { NK1: 2, OBX: 3, TQ1: 4, ZZZ: 5 },
      }),
    )

    expect(spec.instances).toEqual([
      { segment: 'NK1', count: 2 },
      { segment: 'OBX', count: 3 },
    ])
  })

  it('sends a count past the bound as typed, for the backend to refuse with the bound in its sentence', () => {
    const spec = buildGenerationSpec(
      form({ repeatable: [{ segment: 'NK1', maxInstances: 3 }], instanceCounts: { NK1: 4 } }),
    )

    expect(spec.instances).toEqual([{ segment: 'NK1', count: 4 }])
  })

  it('sends a local row count with its trimmed id, and no count for a blank id or a count of one', () => {
    const spec = buildGenerationSpec(
      form({
        segments: [
          { id: '1', segmentId: ' ZXT ', count: 2 },
          { id: '2', segmentId: ' ', count: 3 },
          { id: '3', segmentId: 'ZYT', count: 1 },
          { id: '4', segmentId: 'ZWT', count: 2.5 },
        ],
      }),
    )

    expect(spec.instances).toEqual([{ segment: 'ZXT', count: 2 }])
  })
})

describe('carriedRepeats', () => {
  it('keeps every required repeatable segment, and an optional one only while ticked', () => {
    const repeatable = [
      { segment: 'NK1', maxInstances: 3 },
      { segment: 'OBX', maxInstances: null },
    ]

    expect(carriedRepeats({ repeatable, offered: ['NK1'], optionalSegs: [] })).toEqual([
      { segment: 'OBX', maxInstances: null },
    ])
    expect(carriedRepeats({ repeatable, offered: ['NK1'], optionalSegs: ['NK1'] })).toEqual(
      repeatable,
    )
  })
})
