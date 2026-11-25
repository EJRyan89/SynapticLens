import { act, render, screen, fireEvent, waitFor, within } from '@testing-library/react'
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'

import { PROFILE_CATALOGUE } from '../test/profileCatalogue.js'
import { deferred } from '../test/deferred.js'
import { REJECTED_LOADS } from '../test/rejectedLoads.js'

vi.mock('../api/http.js', () => ({
  Api: {
    // The conformance target picker reads the served profile catalogue.
    profileCatalogue: vi.fn(() => Promise.resolve(PROFILE_CATALOGUE)),
    generatableTypes: vi.fn(() =>
      Promise.resolve({ types: ['ADT^A01', 'ORU^R01'], targetWarnings: [] }),
    ),
    optionalSegments: vi.fn(() =>
      Promise.resolve({ segments: ['NK1', 'PV1', 'TQ1'], repeatable: [], targetWarnings: [] }),
    ),
    generate: vi.fn(() =>
      Promise.resolve({
        templateId: 'gen1',
        name: 'generated-ADT^A01',
        messageCount: 2,
        validationResults: [],
        substitutionWarnings: [],
        targetWarnings: [],
      }),
    ),
    templateMessage: vi.fn(() =>
      Promise.resolve({
        index: 0,
        msgType: 'ADT^A01',
        raw: 'MSH|^~\\&|SynapticLens',
        startTime: '2026-01-01T00:00:00Z',
        byteLength: 21,
      }),
    ),
  },
}))

import { Api } from '../api/http.js'
import GeneratorWorkspace from '../generator/GeneratorWorkspace.jsx'
import { SettingsProvider } from '../settings/SettingsProvider.jsx'

// What v2.6 + pcd-dec serves for ORU^R01: the observation opens a group that repeats without bound, as does the
// timing group TQ1 opens, and [PCD-01] admits three next of kin.
const DEC_REPEATABLE = [
  { segment: 'NK1', maxInstances: 3 },
  { segment: 'OBX', maxInstances: null },
  { segment: 'TQ1', maxInstances: null },
]

const renderWorkspace = () =>
  render(
    <SettingsProvider>
      <GeneratorWorkspace />
    </SettingsProvider>,
  )

/**
 * Waits for the offered message types, not only for the select that lists them. The select renders, disabled,
 * before they arrive, and Generate stays disabled until a type is chosen, so a test that waited for the select
 * alone could click a disabled button, or change a type that is not yet on offer, and send nothing.
 */
const untilTheTypesArrive = () =>
  waitFor(() => expect(screen.getByTestId('msg-type')).toBeEnabled())

const specOf = (call: number = 0) =>
  vi.mocked(Api.generate).mock.calls[call][0] as { spec: Record<string, unknown> }

beforeEach(() => {
  localStorage.clear()
  vi.clearAllMocks()
  // `clearAllMocks` resets calls but *keeps* implementations, so a `mockResolvedValue` set inside one test
  // silently becomes the next one's fixture — the mock-leakage trap in `docs/guidelines/code-review.md`.
  vi.mocked(Api.generatableTypes).mockResolvedValue({
    types: ['ADT^A01', 'ORU^R01'],
    targetWarnings: [],
  })
  // The real v2.6 + pcd-dec answer for ORU^R01, so the fixture is a thing the backend actually serves.
  vi.mocked(Api.optionalSegments).mockResolvedValue({
    segments: ['NK1', 'PV1', 'TQ1'],
    repeatable: DEC_REPEATABLE,
    targetWarnings: [],
  })
  vi.mocked(Api.generate).mockResolvedValue({
    templateId: 'gen1',
    name: 'generated-ADT^A01',
    messageCount: 2,
    validationResults: [],
    substitutionWarnings: [],
    targetWarnings: [],
  } as Awaited<ReturnType<typeof Api.generate>>)
})

afterEach(() => {
  vi.restoreAllMocks() // the `console.error` spies; the `Api` mocks are `vi.fn`s, which this leaves alone
})

describe('GeneratorWorkspace', () => {
  it('offers the types the backend says it can synthesize', async () => {
    renderWorkspace()

    // `findByTestId` resolves as soon as the <select> exists, which is before the generatableTypes promise has
    // populated it — so asserting the value straight after was racing that update. Waiting for the value is
    // deterministic and makes no timing claim; the element being present was never the thing under test.
    const picker = await screen.findByTestId('msg-type')
    await waitFor(() => expect(picker).toHaveValue('ADT^A01'))
    expect(screen.getByRole('option', { name: 'ORU^R01' })).toBeInTheDocument()
  })

  it('posts the spec it was given, under the target chosen for this run', async () => {
    renderWorkspace()
    await untilTheTypesArrive()

    fireEvent.change(screen.getByTestId('msg-type'), { target: { value: 'ORU^R01' } })
    fireEvent.change(screen.getByTestId('count'), { target: { value: '3' } })
    // Override the app-wide target for this run — the picker is seeded from settings, not bound to them.
    fireEvent.click(screen.getByTestId('hl7-version-V251'))
    fireEvent.click(screen.getByRole('button', { name: 'Generate' }))

    await waitFor(() => expect(Api.generate).toHaveBeenCalled())
    expect(specOf().spec).toMatchObject({
      msgType: 'ORU^R01',
      count: 3,
      // DEC, the default, is defined over v2.6 only, so choosing v2.5.1 for this run drops it.
      standard: { version: 'V251', profiles: [] },
    })
    // The settings value is untouched: this was a per-run choice, not a preference change.
    expect(JSON.parse(localStorage.getItem('synapticlens.settings') ?? '{}')).not.toMatchObject({
      hl7: { standard: { version: 'V251' } },
    })
  })

  /**
   * Blank means "keep the default", not "set it to empty". The distinction is load-bearing: the routing
   * defaults exist because MSH-3..6 are required under IHE, so sending empty strings would generate messages
   * the tool's own validator rejects.
   */
  it('omits the content fields the user left blank', async () => {
    renderWorkspace()
    await untilTheTypesArrive()

    fireEvent.click(screen.getByRole('button', { name: 'Message content' }))
    fireEvent.change(screen.getByLabelText('Sending application (MSH-3)'), {
      target: { value: 'WARD01' },
    })
    fireEvent.click(screen.getByRole('button', { name: 'Generate' }))

    await waitFor(() => expect(Api.generate).toHaveBeenCalled())
    const spec = specOf().spec
    expect(spec.sendingApplication).toBe('WARD01')
    expect(spec).not.toHaveProperty('sendingFacility')
    expect(spec).not.toHaveProperty('patientId')
    // The demographics go further: their default is *unvalued*, so an untouched one must not travel as an
    // empty string either — PID-11 and PID-13 are required-but-may-be-empty, and a valued-but-blank composite
    // is a different claim from an absent one.
    expect(spec).not.toHaveProperty('patientBirthDate')
    expect(spec).not.toHaveProperty('patientSex')
    expect(spec).not.toHaveProperty('patientPhone')
  })

  /**
   * The demographics reach the spec, and neither of the two typed controls can carry a malformed value.
   *
   * A date input yields `YYYY-MM-DD`, which the backend's `DateOnly` reads; the sex is one of the contract's
   * own members rather than a code typed by hand. That is what keeps the "generated output validates clean"
   * guarantee unconditional for anything this form can produce — PID-7 is a DTM whose format the profiles
   * constrain, and a free text box would have made violating it a keystroke away.
   */
  it('posts the demographics, including the two controls that are not free text', async () => {
    renderWorkspace()
    await untilTheTypesArrive()

    fireEvent.click(screen.getByRole('button', { name: 'Message content' }))
    fireEvent.change(screen.getByLabelText('Date of birth (PID-7)'), {
      target: { value: '1980-01-01' },
    })
    fireEvent.change(screen.getByLabelText('Administrative sex (PID-8)'), {
      target: { value: 'Female' },
    })
    fireEvent.change(screen.getByLabelText('Street address (PID-11)'), {
      target: { value: '12 Elm St' },
    })
    fireEvent.change(screen.getByLabelText('Home phone (PID-13)'), { target: { value: '5551234' } })
    fireEvent.click(screen.getByRole('button', { name: 'Generate' }))

    await waitFor(() => expect(Api.generate).toHaveBeenCalled())
    expect(specOf().spec).toMatchObject({
      patientBirthDate: '1980-01-01',
      // The member name, never the wire code — HL7 Table 0001 is the backend's to own, and a renderer that
      // knew 'F' would be a second copy of it.
      patientSex: 'Female',
      patientStreet: '12 Elm St',
      patientPhone: '5551234',
    })
    // The city was left blank, so it is absent rather than an empty component in the address.
    expect(specOf().spec).not.toHaveProperty('patientCity')
  })

  it('shows the validator verdict on what it just produced', async () => {
    vi.mocked(Api.generate).mockResolvedValue({
      templateId: 'gen1',
      name: 'generated-ADT^A01',
      messageCount: 2,
      validationResults: [
        {
          messageIndex: 1,
          severity: 'Error',
          ruleName: 'RequiredField',
          segment: 'MSH',
          segmentOccurrence: 1,
          fieldIndex: 4,
          detail: 'MSH-4 is required.',
        },
      ],
      substitutionWarnings: [],
      targetWarnings: [],
    } as Awaited<ReturnType<typeof Api.generate>>)
    renderWorkspace()
    await untilTheTypesArrive()

    fireEvent.click(screen.getByRole('button', { name: 'Generate' }))

    expect(await screen.findByText('MSH-4 is required.')).toBeInTheDocument()
    expect(screen.getByTestId('generated-name')).toHaveTextContent('generated-ADT^A01')
  })

  /**
   * The Validator's late-answer trap from the other side of the pair: the result shown is the one the last click
   * asked for, so a first set the backend finishes after the second cannot replace it.
   */
  describe('when an earlier generation answers after a later one', () => {
    type Generated = Awaited<ReturnType<typeof Api.generate>>
    const generatedAs = (name: string) =>
      ({
        templateId: name,
        name,
        messageCount: 2,
        validationResults: [],
        substitutionWarnings: [],
        targetWarnings: [],
      }) as Generated

    it('keeps the later set', async () => {
      const first = deferred<Generated>()
      vi.mocked(Api.generate)
        .mockReturnValueOnce(first.promise)
        .mockResolvedValueOnce(generatedAs('generated-ORU^R01'))
      renderWorkspace()
      await untilTheTypesArrive()
      fireEvent.click(screen.getByRole('button', { name: 'Generate' }))
      fireEvent.change(screen.getByTestId('msg-type'), { target: { value: 'ORU^R01' } })
      fireEvent.click(screen.getByRole('button', { name: 'Generate' }))
      await waitFor(() =>
        expect(screen.getByTestId('generated-name')).toHaveTextContent('generated-ORU^R01'),
      )

      await act(async () => first.resolve(generatedAs('generated-ADT^A01')))

      expect(screen.getByTestId('generated-name')).toHaveTextContent('generated-ORU^R01')
    })

    it('does not report the earlier generation failing', async () => {
      const first = deferred<Generated>()
      vi.mocked(Api.generate)
        .mockReturnValueOnce(first.promise)
        .mockResolvedValueOnce(generatedAs('generated-ORU^R01'))
      renderWorkspace()
      await untilTheTypesArrive()
      fireEvent.click(screen.getByRole('button', { name: 'Generate' }))
      fireEvent.click(screen.getByRole('button', { name: 'Generate' }))
      await screen.findByTestId('generated-name')

      await act(async () => first.reject(new Error('the earlier spec was refused')))

      expect(screen.queryByText(/was refused/)).not.toBeInTheDocument()
      expect(screen.queryByText('Generation failed.')).not.toBeInTheDocument()
    })

    it('keeps the later failure when the earlier generation answers last', async () => {
      const first = deferred<Generated>()
      vi.mocked(Api.generate)
        .mockReturnValueOnce(first.promise)
        .mockRejectedValueOnce(new Error('the later spec was refused'))
      renderWorkspace()
      await untilTheTypesArrive()
      fireEvent.click(screen.getByRole('button', { name: 'Generate' }))
      fireEvent.click(screen.getByRole('button', { name: 'Generate' }))
      expect(await screen.findByText(/was refused/)).toBeInTheDocument()

      await act(async () => first.resolve(generatedAs('generated-ADT^A01')))

      expect(screen.getByText(/was refused/)).toBeInTheDocument()
      expect(screen.queryByTestId('generated-name')).not.toBeInTheDocument()
    })
  })

  /**
   * The defect this tab shipped with: the type list ignored the target, so ticking DEC left ten of eleven
   * offered types generating a message the panel beside them then reported as invalid.
   */
  it('re-asks for the types when the conformance target changes', async () => {
    renderWorkspace()
    await untilTheTypesArrive()
    expect(Api.generatableTypes).toHaveBeenCalledWith({
      version: 'V26',
      profiles: [{ profileId: 'pcd-dec' }],
    })

    fireEvent.click(screen.getByTestId('hl7-version-V251'))

    // DEC cannot be hosted over v2.5.1, so the new target carries no profile.
    await waitFor(() =>
      expect(Api.generatableTypes).toHaveBeenCalledWith({ version: 'V251', profiles: [] }),
    )
  })

  /** A selection the new target no longer admits would generate a message that target rejects. */
  it('drops a selected type the new target no longer admits', async () => {
    renderWorkspace()
    await untilTheTypesArrive()
    fireEvent.change(screen.getByTestId('msg-type'), { target: { value: 'ORU^R01' } })
    expect(screen.getByTestId('msg-type')).toHaveValue('ORU^R01')

    vi.mocked(Api.generatableTypes).mockResolvedValue({ types: ['ADT^A01'], targetWarnings: [] })
    fireEvent.click(screen.getByTestId('hl7-version-V251'))

    await waitFor(() => expect(screen.getByTestId('msg-type')).toHaveValue('ADT^A01'))
  })

  /** A target that admits nothing must say so, not present an empty dropdown to interpret. */
  it('explains an empty list rather than offering nothing silently', async () => {
    vi.mocked(Api.generatableTypes).mockResolvedValue({ types: [], targetWarnings: [] })
    renderWorkspace()

    expect(await screen.findByText(/admits no message type/)).toBeInTheDocument()
    expect(screen.getByTestId('msg-type')).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Generate' })).toBeDisabled()
  })

  /**
   * And where the backend knows *why* it admits nothing, that reason is on screen.
   *
   * The generic message above cannot distinguish "this profile has nothing to synthesize" from "this target is
   * an incoherent claim", and only the second is a mistake to fix. With no type offered there is no generate
   * request to make, so this panel is the only place the warning can ever reach the user.
   */
  it('names the profile whose version does not match the target', async () => {
    vi.mocked(Api.generatableTypes).mockResolvedValue({
      types: [],
      targetWarnings: [
        { kind: 'ProfileNotDefinedOverVersion', subject: 'pcd-dec', requiredVersion: 'V26' },
      ],
    })
    renderWorkspace()

    const warning = await screen.findByText(/pcd-dec/)
    // The version reads as the picker labels it, rather than as the enum name the wire carries.
    expect(warning).toHaveTextContent('HL7 v2.6')
  })

  /**
   * A request that never came back is not an answer of "none".
   *
   * A `catch` that sets the list to `[]` renders a failed fetch as the same reassuring "this target admits
   * nothing" as a target that genuinely admits nothing — the empty-collection trap in
   * `docs/guidelines/code-review.md`, in the one code path this feature is about.
   */
  it('reports a failed type request as a failure rather than as an empty target', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {})
    vi.mocked(Api.generatableTypes).mockRejectedValue(REJECTED_LOADS.answeredWithoutReason.cause)
    renderWorkspace()

    expect(
      await screen.findByText(
        'The message types for this target could not be loaded, so none are listed. Nothing is being claimed ' +
          'about the target — the request failed before it said anything about it.',
      ),
    ).toBeInTheDocument()
    expect(screen.queryByText(/admits no message type/)).not.toBeInTheDocument()
  })

  /**
   * A backend that is not there and an endpoint that answered with its reason are fixed in different places, so
   * the line names which — and the console hears the whole error, which the sentence condenses.
   */
  it.each([
    ['the backend is not answering', REJECTED_LOADS.unreachable],
    ['the backend said why', REJECTED_LOADS.answeredWithReason],
  ])('names the failure when the type request fails because %s', async (_, load) => {
    const reported = vi.spyOn(console, 'error').mockImplementation(() => {})
    vi.mocked(Api.generatableTypes).mockRejectedValue(load.cause)
    renderWorkspace()

    expect(await screen.findByText(load.says)).toBeInTheDocument()
    expect(reported).toHaveBeenCalledWith(
      '[SynapticLens] loading the generatable message types failed:',
      load.cause,
    )
  })

  /**
   * The escape hatch from the seven typed fields: any path, any value, on every message by default.
   */
  it('sends the field paths the user added, uniform by default', async () => {
    renderWorkspace()
    await untilTheTypesArrive()

    fireEvent.click(screen.getByRole('button', { name: 'Message content' }))
    fireEvent.click(screen.getByRole('button', { name: 'Add a field' }))
    fireEvent.change(screen.getByLabelText('Field path'), { target: { value: ' OBX.5 ' } })
    fireEvent.change(screen.getByLabelText('Value'), { target: { value: '99' } })
    fireEvent.click(screen.getByRole('button', { name: 'Generate' }))

    await waitFor(() => expect(Api.generate).toHaveBeenCalled())
    expect(specOf().spec.fields).toEqual([{ path: 'OBX.5', mode: 'Uniform', values: ['99'] }])
  })

  /**
   * The feature: several values, taken in turn, so one source carries several patients or devices.
   */
  it('sends each line as a separate value when the row is set to cycle', async () => {
    renderWorkspace()
    await untilTheTypesArrive()

    fireEvent.click(screen.getByRole('button', { name: 'Message content' }))
    fireEvent.click(screen.getByRole('button', { name: 'Add a field' }))
    fireEvent.change(screen.getByLabelText('Field path'), { target: { value: 'MSH.3' } })
    fireEvent.click(screen.getByRole('radio', { name: 'Cycle' }))
    fireEvent.change(screen.getByLabelText('Value'), {
      target: { value: 'WARD-A\n\n  WARD-B  \n' },
    })
    fireEvent.click(screen.getByRole('button', { name: 'Generate' }))

    await waitFor(() => expect(Api.generate).toHaveBeenCalled())
    // Blank lines dropped, each value trimmed — a newline is the one separator an HL7 value cannot contain.
    expect(specOf().spec.fields).toEqual([
      { path: 'MSH.3', mode: 'Cycle', values: ['WARD-A', 'WARD-B'] },
    ])
  })

  /**
   * Switching modes must not discard what was typed.
   *
   * This is why the value editor is a Textarea in both modes rather than an Input for Uniform: an Input cannot
   * show or hold lines 2+, so the switch would silently drop them.
   */
  it('keeps every typed value when the mode is switched back and forth', async () => {
    renderWorkspace()
    await untilTheTypesArrive()

    fireEvent.click(screen.getByRole('button', { name: 'Message content' }))
    fireEvent.click(screen.getByRole('button', { name: 'Add a field' }))
    fireEvent.change(screen.getByLabelText('Field path'), { target: { value: 'MSH.3' } })
    fireEvent.click(screen.getByRole('radio', { name: 'Cycle' }))
    fireEvent.change(screen.getByLabelText('Value'), { target: { value: 'A\nB' } })

    fireEvent.click(screen.getByRole('radio', { name: 'Uniform' }))
    expect(screen.getByLabelText('Value')).toHaveValue('A\nB')

    fireEvent.click(screen.getByRole('radio', { name: 'Cycle' }))
    expect(screen.getByLabelText('Value')).toHaveValue('A\nB')
  })

  /**
   * A blank *value* is a real edit — it is how a message that violates a required field gets generated — so
   * only a blank path drops the row. Filtering on the value instead would quietly make that case impossible.
   */
  it('drops rows with no path but keeps a deliberately empty value', async () => {
    renderWorkspace()
    await untilTheTypesArrive()

    fireEvent.click(screen.getByRole('button', { name: 'Message content' }))
    fireEvent.click(screen.getByRole('button', { name: 'Add a field' }))
    fireEvent.click(screen.getByRole('button', { name: 'Add a field' }))
    const paths = screen.getAllByLabelText('Field path')
    fireEvent.change(paths[0], { target: { value: 'MSH.3' } })
    // paths[1] is left blank, and so is its value.
    fireEvent.click(screen.getByRole('button', { name: 'Generate' }))

    await waitFor(() => expect(Api.generate).toHaveBeenCalled())
    // No values at all is sent as such, so the backend reports it rather than the form deciding silently.
    expect(specOf().spec.fields).toEqual([{ path: 'MSH.3', mode: 'Uniform', values: [] }])
  })

  /**
   * Removing a row must remove *that* row's text, which an array-index key gets wrong.
   */
  it('removes the row it was asked to remove', async () => {
    renderWorkspace()
    await untilTheTypesArrive()

    fireEvent.click(screen.getByRole('button', { name: 'Message content' }))
    fireEvent.click(screen.getByRole('button', { name: 'Add a field' }))
    fireEvent.click(screen.getByRole('button', { name: 'Add a field' }))
    const paths = screen.getAllByLabelText('Field path')
    fireEvent.change(paths[0], { target: { value: 'FIRST.1' } })
    fireEvent.change(paths[1], { target: { value: 'SECOND.1' } })

    fireEvent.click(screen.getAllByRole('button', { name: 'Remove this field' })[0])

    const remaining = screen.getAllByLabelText('Field path')
    expect(remaining).toHaveLength(1)
    expect(remaining[0]).toHaveValue('SECOND.1')
  })

  /**
   * The half of locally defined segment generation that only the backend could reach.
   *
   * A locally defined segment is appended after the ones the structure requires, **in the order listed**, and
   * arrives empty — so adding `ZXT` here and setting `ZXT.3` in the field rows above is one flow through two
   * controls, which is why they share a panel.
   */
  it('sends the local segments in the order they were added', async () => {
    renderWorkspace()
    await untilTheTypesArrive()

    fireEvent.click(screen.getByRole('button', { name: 'Message content' }))
    fireEvent.click(screen.getByRole('button', { name: 'Add a segment' }))
    fireEvent.click(screen.getByRole('button', { name: 'Add a segment' }))
    const ids = screen.getAllByLabelText('Segment id')
    fireEvent.change(ids[0], { target: { value: ' ZXT ' } })
    fireEvent.change(ids[1], { target: { value: 'ZQQ' } })
    fireEvent.click(screen.getByRole('button', { name: 'Generate' }))

    await waitFor(() => expect(Api.generate).toHaveBeenCalled())
    expect(specOf().spec.localSegments).toEqual(['ZXT', 'ZQQ'])
  })

  /**
   * The two halves of "drop nothing that was typed, correct nothing that was".
   *
   * A row with no id is not a row — the same rule the field rows apply to a blank path, and not a judgement about
   * the id. An id that is merely *wrong* travels exactly as typed: `zxt` is refused by the backend for its case,
   * so a form that silently upper-cased it would be a second copy of a rule that lives in one place.
   */
  it('drops a blank local segment row and sends a wrong id exactly as typed', async () => {
    renderWorkspace()
    await untilTheTypesArrive()

    fireEvent.click(screen.getByRole('button', { name: 'Message content' }))
    fireEvent.click(screen.getByRole('button', { name: 'Add a segment' }))
    fireEvent.click(screen.getByRole('button', { name: 'Add a segment' }))
    const ids = screen.getAllByLabelText('Segment id')
    fireEvent.change(ids[0], { target: { value: 'zxt' } })
    // ids[1] is left blank.
    fireEvent.click(screen.getByRole('button', { name: 'Generate' }))

    await waitFor(() => expect(Api.generate).toHaveBeenCalled())
    expect(specOf().spec.localSegments).toEqual(['zxt'])
  })

  /** Removing a row must remove *that* row's id, which an array-index key gets wrong. */
  it('removes the local segment row it was asked to remove', async () => {
    renderWorkspace()
    await untilTheTypesArrive()

    fireEvent.click(screen.getByRole('button', { name: 'Message content' }))
    fireEvent.click(screen.getByRole('button', { name: 'Add a segment' }))
    fireEvent.click(screen.getByRole('button', { name: 'Add a segment' }))
    const ids = screen.getAllByLabelText('Segment id')
    fireEvent.change(ids[0], { target: { value: 'ZXT' } })
    fireEvent.change(ids[1], { target: { value: 'ZQQ' } })

    fireEvent.click(screen.getAllByRole('button', { name: 'Remove this segment' })[0])

    const remaining = screen.getAllByLabelText('Segment id')
    expect(remaining).toHaveLength(1)
    expect(remaining[0]).toHaveValue('ZQQ')
  })

  /**
   * What keeps this control honest, and the reason it needs no validation of its own.
   *
   * The backend refuses a malformed id, a duplicate, and an id an applied profile defines — PAM's `ZBE` — each
   * with a 400 naming the reason. The form reimplements none of that: it shows the sentence that came back. The
   * error line was reached by nothing before this test, which is what made "surface it, don't mirror it" a claim
   * with no guard behind it.
   */
  it('shows the backend reason for a refused local segment, not the generic failure', async () => {
    const refusal =
      "'ZZ' is not a locally defined segment id: one is three characters, beginning with 'Z' and followed by two upper-case letters or digits."
    vi.mocked(Api.generate).mockRejectedValue({ response: { data: refusal } })
    renderWorkspace()
    await untilTheTypesArrive()

    fireEvent.click(screen.getByRole('button', { name: 'Message content' }))
    fireEvent.click(screen.getByRole('button', { name: 'Add a segment' }))
    fireEvent.change(screen.getByLabelText('Segment id'), { target: { value: 'ZZ' } })
    fireEvent.click(screen.getByRole('button', { name: 'Generate' }))

    expect(await screen.findByText(refusal)).toBeInTheDocument()
    expect(screen.queryByText('Generation failed.')).not.toBeInTheDocument()
  })

  const openContent = () => fireEvent.click(screen.getByRole('button', { name: 'Message content' }))

  /**
   * The offer is read, never mirrored.
   *
   * Which standard optional segments a target publishes a position for depends on the profiles it resolves and
   * on the message type, and the four conditions behind that answer live in `Hl7MessageGenerator`. A list
   * written in the form would be a second copy free to disagree — the same argument that made the message-type
   * list served rather than hardcoded.
   */
  it('offers the optional segments the target and type publish, none ticked', async () => {
    renderWorkspace()
    await untilTheTypesArrive()
    await waitFor(() => expect(Api.optionalSegments).toHaveBeenCalled())

    openContent()

    // `toHaveBeenCalled` fires when the request is *made*; the chips appear when it resolves. Reading them
    // synchronously here is the `findBy*`-as-barrier race in `docs/guidelines/code-review.md`.
    await screen.findByRole('checkbox', { name: 'NK1' })
    for (const id of ['NK1', 'PV1', 'TQ1']) {
      expect(screen.getByRole('checkbox', { name: id })).not.toBeChecked()
    }
  })

  /**
   * Listing order carries no meaning here, unlike the local rows above — the published structure decides
   * placement — so this asserts the *set*, and the control offers no reordering for the same reason.
   */
  it('sends the ticked optional segments in the spec', async () => {
    renderWorkspace()
    await untilTheTypesArrive()
    await waitFor(() => expect(Api.optionalSegments).toHaveBeenCalled())

    openContent()
    await screen.findByRole('checkbox', { name: 'TQ1' })
    // Ticked in the reverse of the offer's order, to pin that the posted array does not follow the clicks.
    fireEvent.click(screen.getByRole('checkbox', { name: 'TQ1' }))
    fireEvent.click(screen.getByRole('checkbox', { name: 'NK1' }))
    fireEvent.click(screen.getByRole('button', { name: 'Generate' }))

    await waitFor(() => expect(Api.generate).toHaveBeenCalled())
    expect(specOf().spec.optionalSegments).toEqual(['NK1', 'TQ1'])
  })

  /** The offer narrows by *both*, so a dependency array of `[standard]` alone would serve a stale list. */
  it('asks again when the message type changes, not only the target', async () => {
    renderWorkspace()
    await untilTheTypesArrive()
    await waitFor(() =>
      expect(Api.optionalSegments).toHaveBeenCalledWith('ADT^A01', expect.anything()),
    )

    fireEvent.change(screen.getByTestId('msg-type'), { target: { value: 'ORU^R01' } })

    await waitFor(() =>
      expect(Api.optionalSegments).toHaveBeenCalledWith('ORU^R01', expect.anything()),
    )
  })

  /**
   * A selection the new offer no longer admits must not survive — the same reconciliation the message type
   * itself gets when a target stops listing it.
   *
   * The assertion that matters is the *return*, not the disappearance. `generate` filters the ticks through the
   * current offer, so a stale one can never reach the spec anyway — which means asserting only on the posted
   * array would pass with no pruning at all (checked: it does). What pruning actually buys is that a segment
   * coming back on offer comes back **unticked**, rather than silently re-arming a choice the user made for a
   * different message type.
   */
  it('drops a ticked segment the new offer no longer contains, and does not re-arm it', async () => {
    renderWorkspace()
    await untilTheTypesArrive()
    await waitFor(() => expect(Api.optionalSegments).toHaveBeenCalled())

    openContent()
    await screen.findByRole('checkbox', { name: 'NK1' })
    fireEvent.click(screen.getByRole('checkbox', { name: 'NK1' }))

    vi.mocked(Api.optionalSegments).mockResolvedValue({
      segments: ['PV1'],
      repeatable: [],
      targetWarnings: [],
    })
    fireEvent.change(screen.getByTestId('msg-type'), { target: { value: 'ORU^R01' } })
    await waitFor(() => expect(screen.queryByRole('checkbox', { name: 'NK1' })).toBeNull())

    fireEvent.click(screen.getByRole('button', { name: 'Generate' }))
    await waitFor(() => expect(Api.generate).toHaveBeenCalled())
    expect(specOf().spec.optionalSegments).toEqual([])

    // NK1 is published again for the original type. It must arrive unticked.
    vi.mocked(Api.optionalSegments).mockResolvedValue({
      segments: ['NK1', 'PV1', 'TQ1'],
      repeatable: DEC_REPEATABLE,
      targetWarnings: [],
    })
    fireEvent.change(screen.getByTestId('msg-type'), { target: { value: 'ADT^A01' } })

    await waitFor(() => expect(screen.getByRole('checkbox', { name: 'NK1' })).toBeInTheDocument())
    expect(screen.getByRole('checkbox', { name: 'NK1' })).not.toBeChecked()
  })

  /**
   * "Could not ask" and "nothing on offer" are different facts, and the reassuring one must not stand in for
   * the other — the empty-collection trap in `docs/guidelines/code-review.md`, which the message-type list
   * already has its own guard for.
   */
  it('reads a failed offer request differently from an empty offer', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {})
    vi.mocked(Api.optionalSegments).mockRejectedValue(REJECTED_LOADS.answeredWithoutReason.cause)
    renderWorkspace()
    await untilTheTypesArrive()
    await waitFor(() => expect(Api.optionalSegments).toHaveBeenCalled())

    openContent()

    expect(
      await screen.findByText(
        'The optional segments for this target and message type could not be loaded, so none are listed. ' +
          'Nothing is being claimed about the target — the request failed before it said anything about it.',
      ),
    ).toBeInTheDocument()
    expect(screen.queryByText(/publish no optional position to add/)).toBeNull()
  })

  it.each([
    ['the backend is not answering', REJECTED_LOADS.unreachable],
    ['the backend said why', REJECTED_LOADS.answeredWithReason],
  ])('names the failure when the offer request fails because %s', async (_, load) => {
    const reported = vi.spyOn(console, 'error').mockImplementation(() => {})
    vi.mocked(Api.optionalSegments).mockRejectedValue(load.cause)
    renderWorkspace()
    await untilTheTypesArrive()

    openContent()

    expect(await screen.findByText(load.says)).toBeInTheDocument()
    expect(reported).toHaveBeenCalledWith(
      '[SynapticLens] loading the optional segments on offer failed:',
      load.cause,
    )
  })

  it('says so when the target and type publish no optional position at all', async () => {
    vi.mocked(Api.optionalSegments).mockResolvedValue({
      segments: [],
      repeatable: [],
      targetWarnings: [],
    })
    renderWorkspace()
    await untilTheTypesArrive()
    await waitFor(() => expect(Api.optionalSegments).toHaveBeenCalled())

    openContent()

    expect(await screen.findByText(/publish no optional position to add/)).toBeInTheDocument()
    expect(screen.queryByText(/The optional segments for this target/)).toBeNull()
  })

  /**
   * A count box appears for each repeatable segment the message carries — a required one at once, an optional
   * one only once ticked — and what is typed reaches the spec as the instance count.
   */
  it('offers a count for each repeatable segment the message carries, and sends it', async () => {
    renderWorkspace()
    await untilTheTypesArrive()
    await waitFor(() => expect(Api.optionalSegments).toHaveBeenCalled())

    openContent()
    await screen.findByTestId('instances-OBX')
    expect(screen.queryByTestId('instances-NK1')).toBeNull()
    expect(screen.getByTestId('instances-OBX')).not.toHaveAttribute('max')

    fireEvent.click(screen.getByRole('checkbox', { name: 'NK1' }))
    const nk1 = await screen.findByTestId('instances-NK1')
    expect(nk1).toHaveAttribute('max', '3')

    fireEvent.change(screen.getByTestId('instances-OBX'), { target: { value: '3' } })
    fireEvent.change(nk1, { target: { value: '2' } })
    fireEvent.click(screen.getByRole('button', { name: 'Generate' }))

    await waitFor(() => expect(Api.generate).toHaveBeenCalled())
    expect(specOf().spec.instances).toEqual([
      { segment: 'NK1', count: 2 },
      { segment: 'OBX', count: 3 },
    ])
  })

  /**
   * A count typed against one type must not survive onto another whose offer drops the segment — and must not
   * come back armed when the segment does, for the reason a tick does not.
   */
  it('drops a count the new offer no longer contains, and does not re-arm it', async () => {
    renderWorkspace()
    await untilTheTypesArrive()
    await waitFor(() => expect(Api.optionalSegments).toHaveBeenCalled())

    openContent()
    fireEvent.change(await screen.findByTestId('instances-OBX'), { target: { value: '3' } })

    vi.mocked(Api.optionalSegments).mockResolvedValue({
      segments: [],
      repeatable: [],
      targetWarnings: [],
    })
    fireEvent.change(screen.getByTestId('msg-type'), { target: { value: 'ORU^R01' } })
    await waitFor(() => expect(screen.queryByTestId('instances-OBX')).toBeNull())
    expect(screen.getByText(/can repeat under this target/)).toBeInTheDocument()

    vi.mocked(Api.optionalSegments).mockResolvedValue({
      segments: ['NK1', 'PV1', 'TQ1'],
      repeatable: DEC_REPEATABLE,
      targetWarnings: [],
    })
    fireEvent.change(screen.getByTestId('msg-type'), { target: { value: 'ADT^A01' } })

    expect(await screen.findByTestId('instances-OBX')).toHaveValue(null)
  })

  // One change event per keystroke, from a cleared box: the shape a single change to the final value cannot see.
  it('takes the count, spacing and an instance count typed a keystroke at a time', async () => {
    renderWorkspace()
    await untilTheTypesArrive()
    await waitFor(() => expect(Api.optionalSegments).toHaveBeenCalled())

    const typeEach = (input: HTMLElement, prefixes: string[]) => {
      for (const prefix of prefixes) {
        fireEvent.change(input, { target: { value: prefix } })
        expect(input).toHaveDisplayValue(prefix)
      }
    }
    typeEach(screen.getByTestId('count'), ['', '1', '12'])
    typeEach(screen.getByLabelText('Spacing (ms)'), ['', '0', '05'])
    openContent()
    const obx = await screen.findByTestId('instances-OBX')
    typeEach(obx, ['4', ''])
    fireEvent.click(screen.getByRole('button', { name: 'Generate' }))

    await waitFor(() => expect(Api.generate).toHaveBeenCalled())
    // The cleared instance box is back to its placeholder's one, which asks for nothing extra.
    expect(specOf().spec).toMatchObject({ count: 12, intervalMs: 5, instances: [] })
  })

  it('sends a local segment count with its id', async () => {
    renderWorkspace()
    await untilTheTypesArrive()

    openContent()
    fireEvent.click(screen.getByRole('button', { name: 'Add a segment' }))
    fireEvent.change(screen.getByRole('textbox', { name: 'Segment id' }), {
      target: { value: 'ZXT' },
    })
    fireEvent.change(screen.getByRole('spinbutton', { name: 'How many of this segment' }), {
      target: { value: '2' },
    })
    fireEvent.click(screen.getByRole('button', { name: 'Generate' }))

    await waitFor(() => expect(Api.generate).toHaveBeenCalled())
    expect(specOf().spec.localSegments).toEqual(['ZXT'])
    expect(specOf().spec.instances).toEqual([{ segment: 'ZXT', count: 2 }])
  })

  /**
   * A substitution that could not be applied changed nothing; saying nothing would make it look like it had.
   */
  it('reports substitutions the backend could not apply', async () => {
    vi.mocked(Api.generate).mockResolvedValue({
      templateId: 'gen1',
      name: 'generated-ADT^A01',
      messageCount: 2,
      validationResults: [],
      substitutionWarnings: [
        {
          messageIndex: 0,
          path: 'ZZZ.1',
          detail: 'Segment ZZZ not present in message 0; skipped.',
        },
      ],
      targetWarnings: [],
    } as Awaited<ReturnType<typeof Api.generate>>)
    renderWorkspace()
    await untilTheTypesArrive()

    fireEvent.click(screen.getByRole('button', { name: 'Generate' }))

    const warnings = await screen.findByTestId('substitution-warnings')
    expect(warnings).toHaveTextContent('ZZZ.1')
  })

  /**
   * One typo'd path in a set of many is one mistake, not one finding per message.
   *
   * The backend reports per message — right for the Simulator, where messages genuinely differ — but every
   * message in a generated set has the same structure, so the same path fails identically in all of them.
   * Found by generating against the running API, not by a test, which is why there is a test now.
   */
  it('groups a repeated warning into one row and counts the rest', async () => {
    vi.mocked(Api.generate).mockResolvedValue({
      templateId: 'gen1',
      name: 'generated-ADT^A01',
      messageCount: 3,
      validationResults: [],
      substitutionWarnings: [0, 1, 2].map((messageIndex) => ({
        messageIndex,
        path: 'ZZZ.1',
        detail: `Segment ZZZ not present in message ${messageIndex}; skipped.`,
      })),
      targetWarnings: [],
    } as Awaited<ReturnType<typeof Api.generate>>)
    renderWorkspace()
    await untilTheTypesArrive()

    fireEvent.click(screen.getByRole('button', { name: 'Generate' }))

    const warnings = await screen.findByTestId('substitution-warnings')
    expect(within(warnings).getAllByRole('listitem')).toHaveLength(1)
    expect(warnings).toHaveTextContent('also in 2 more')
  })

  it('says nothing about substitutions when every one applied', async () => {
    renderWorkspace()
    await untilTheTypesArrive()

    fireEvent.click(screen.getByRole('button', { name: 'Generate' }))

    await screen.findByTestId('generated-name')
    expect(screen.queryByTestId('substitution-warnings')).not.toBeInTheDocument()
  })

  it('opens the message a finding names', async () => {
    renderWorkspace()
    await untilTheTypesArrive()
    fireEvent.click(screen.getByRole('button', { name: 'Generate' }))

    fireEvent.click(await screen.findByTestId('open-message-1'))

    await waitFor(() => expect(Api.templateMessage).toHaveBeenCalledWith('gen1', 1))
  })
})

/**
 * The sidebar's shape: the issue was that expanding "Message content" put six paragraphs of explanation between
 * the form and Generate, and that the form neither collapsed nor matched the other workspaces' type size.
 */
describe('GeneratorWorkspace — the sidebar', () => {
  it('keeps each subsection’s explanation behind its own help control', async () => {
    renderWorkspace()
    await untilTheTypesArrive()
    fireEvent.click(screen.getByRole('button', { name: 'Message content' }))

    // A phrase from each hint, not the whole text: the assertion is about visibility, not the wording.
    const hints = [
      /left out of the message entirely when blank/,
      /publishes a position for without requiring one/,
      /can carry more than one of/,
      /Z-segments carried after/,
      /Set any field by path/,
    ]
    for (const hint of hints) expect(screen.getByText(hint)).not.toBeVisible()

    fireEvent.click(screen.getByRole('button', { name: 'About Standard optional segments' }))
    expect(screen.getByText(/publishes a position for without requiring one/)).toBeVisible()
    expect(screen.getByText(/Set any field by path/)).not.toBeVisible()
  })

  it('collapses the new-set form, as the Simulator and Receiver collapse theirs', async () => {
    renderWorkspace()
    await untilTheTypesArrive()

    fireEvent.click(screen.getByRole('button', { name: 'New message set' }))
    expect(screen.queryByTestId('msg-type')).not.toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: 'New message set' }))
    expect(screen.getByTestId('msg-type')).toBeInTheDocument()
  })

  it('keeps Generate outside the part of the sidebar that scrolls', async () => {
    // Pinned below the form rather than at the end of it, so nothing expanded above can push it out of reach.
    renderWorkspace()
    await untilTheTypesArrive()
    fireEvent.click(screen.getByRole('button', { name: 'Message content' }))

    const form = screen.getByTestId('generator-form')
    expect(form).toContainElement(screen.getByTestId('msg-type'))
    expect(form).not.toContainElement(screen.getByRole('button', { name: 'Generate' }))
  })

  /**
   * The default target, DEC, defines one message type. A Generator opening on a single choice reads as a fault in
   * the picker unless it says why, and says what to change.
   */
  it('says why only one type is offered, and what to change', async () => {
    vi.mocked(Api.generatableTypes).mockResolvedValue({ types: ['ORU^R01'], targetWarnings: [] })
    renderWorkspace()

    expect(
      await screen.findByText(
        'HL7 v2.6 · DEC admits only ORU^R01. Change the conformance target to generate other types.',
      ),
    ).toBeInTheDocument()
  })

  it('says nothing extra when the target admits several types', async () => {
    renderWorkspace()
    await waitFor(() => expect(screen.getByTestId('msg-type')).toHaveValue('ADT^A01'))

    expect(screen.queryByText(/admits only/)).not.toBeInTheDocument()
  })
})
