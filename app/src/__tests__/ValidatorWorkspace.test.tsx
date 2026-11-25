import { act, render, screen, fireEvent, waitFor } from '@testing-library/react'
import { describe, it, expect, vi, beforeEach } from 'vitest'

import { PROFILE_CATALOGUE } from '../test/profileCatalogue.js'
import { deferred } from '../test/deferred.js'

vi.mock('../api/http.js', () => ({
  Api: {
    // The conformance target picker reads the served profile catalogue.
    profileCatalogue: vi.fn(() => Promise.resolve(PROFILE_CATALOGUE)),
    listTemplates: vi.fn(() =>
      Promise.resolve([
        {
          templateId: 's1',
          name: 'admits.hl7',
          messageCount: 2,
          errorCount: 0,
          warningCount: 0,
          targetWarnings: [],
        },
        {
          templateId: 's2',
          name: 'orders.hl7',
          messageCount: 1,
          errorCount: 3,
          warningCount: 0,
          targetWarnings: [],
        },
      ]),
    ),
    listLibrary: vi.fn(() => Promise.resolve([])),
    validateTemplate: vi.fn(() =>
      Promise.resolve({ templateId: 's1', messageCount: 2, validationResults: [] }),
    ),
    analyse: vi.fn(() =>
      Promise.resolve({
        devices: [],
        compliance: {
          pass: 2,
          fail: 0,
          byMessageType: {},
          violationsByRule: {},
          nonCompliantDevices: [],
        },
        totalMessages: 2,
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
// The Sources panel listens for library changes; without this the real hub module runs against the mocked
// `http.js` above and every test ends with a failed subscription nobody asserted on.
vi.mock('../api/signalr.js', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/signalr.js')>()),
  onSourcesChanged: vi.fn(() => Promise.resolve(() => {})),
}))

import { Api } from '../api/http.js'
import ValidatorWorkspace from '../validator/ValidatorWorkspace.jsx'
import { SettingsProvider } from '../settings/SettingsProvider.jsx'

const renderWorkspace = () =>
  render(
    <SettingsProvider>
      <ValidatorWorkspace />
    </SettingsProvider>,
  )

// Anchored: a row reads "<name> (N msgs)", and a loose match on the name also hits that row's ⤓ save control
// ("Save <name> to library") whenever a library folder is configured.
const pickSource = async (name: string) =>
  fireEvent.click(
    await screen.findByRole('button', { name: new RegExp(`^${name.replace('.', '\\.')} \\(`) }),
  )

/**
 * Two devices interleaved across five messages, so a device's indices are non-contiguous.
 *
 * Contiguous ranges would let a renumbering bug pass: DEVA owning 0 and 1 looks identical whether the strip
 * shows absolute positions or a per-device 0..n. Interleaving is what makes the two distinguishable.
 */
const twoDevices = {
  devices: [
    {
      deviceKey: 'DEVA|FAC',
      messageCount: 3,
      first: '2026-01-01T12:00:01Z',
      last: '2026-01-01T12:00:04Z',
      typeBreakdown: { 'ADT^A01': 3 },
      messageIndices: [0, 3, 4],
      gaps: {
        minMs: 1000,
        maxMs: 8000,
        meanMs: 4500,
        medianMs: 4500,
        p95Ms: 7650,
        p99Ms: 7930,
        stdDevMs: 3500,
        modalIntervalMs: 1000,
        // Device position 1, whose source index is 3. Chosen so the two numbers differ: an outlier at position 0
        // would resolve to source 0 and a panel that never resolved at all would still pass.
        outliers: [
          { afterDevicePosition: 1, gapMs: 8000, reason: 'gap 8000ms > 5000ms threshold' },
        ],
        suspectedMissingCount: 3,
      },
    },
    {
      deviceKey: 'DEVB|FAC',
      messageCount: 2,
      first: '2026-01-01T12:00:02Z',
      last: '2026-01-01T12:00:03Z',
      typeBreakdown: { 'ADT^A01': 2 },
      messageIndices: [1, 2],
      gaps: {
        minMs: 1000,
        maxMs: 1000,
        meanMs: 1000,
        medianMs: 1000,
        p95Ms: 1000,
        p99Ms: 1000,
        stdDevMs: 0,
        modalIntervalMs: 1000,
        outliers: [],
        suspectedMissingCount: 0,
      },
    },
  ],
  compliance: {
    pass: 4,
    fail: 1,
    byMessageType: { 'ADT^A01': { pass: 4, fail: 1 } },
    violationsByRule: { 'MSH-Required': 1 },
    nonCompliantDevices: ['DEVB|FAC'],
  },
  totalMessages: 5,
} as unknown as Awaited<ReturnType<typeof Api.analyse>>

/** All zeros — what a device with one message gets, and what identical timestamps genuinely measure. */
const emptyGaps = {
  minMs: 0,
  maxMs: 0,
  meanMs: 0,
  medianMs: 0,
  p95Ms: 0,
  p99Ms: 0,
  stdDevMs: 0,
  modalIntervalMs: 0,
  outliers: [],
  suspectedMissingCount: 0,
}

/**
 * Arranges the analysis and the verdict to describe the *same* five-message set.
 *
 * Both mocks have to move together: the strip's unnarrowed width comes from the verdict's `messageCount` while
 * the narrowed one comes from the analysis, so leaving the verdict at its two-message default would make
 * "deselecting restores the whole set" assert against a set that was never there.
 */
const arrangeFiveMessagesAcrossTwoDevices = (results: unknown[] = []) => {
  vi.mocked(Api.analyse).mockResolvedValue(twoDevices)
  vi.mocked(Api.validateTemplate).mockResolvedValue({
    templateId: 's1',
    messageCount: 5,
    validationResults: results,
  } as Awaited<ReturnType<typeof Api.validateTemplate>>)
}

beforeEach(() => {
  localStorage.clear()
  vi.clearAllMocks()
  // `clearAllMocks` resets calls but *keeps* implementations, so a `mockResolvedValue` set inside one test
  // silently becomes the next one's fixture. Re-establishing the defaults here is what keeps each test's
  // arrangement its own — the mock-leakage trap in `docs/guidelines/code-review.md`, met on the first run.
  vi.mocked(Api.validateTemplate).mockResolvedValue({
    templateId: 's1',
    messageCount: 2,
    validationResults: [],
    targetWarnings: [],
  } as Awaited<ReturnType<typeof Api.validateTemplate>>)
  vi.mocked(Api.analyse).mockResolvedValue({
    devices: [],
    compliance: {
      pass: 2,
      fail: 0,
      byMessageType: {},
      violationsByRule: {},
      nonCompliantDevices: [],
    },
    totalMessages: 2,
  } as unknown as Awaited<ReturnType<typeof Api.analyse>>)
})

describe('ValidatorWorkspace', () => {
  it('cannot validate until a source is picked', async () => {
    renderWorkspace()

    expect(await screen.findByRole('button', { name: 'Validate' })).toBeDisabled()
    await pickSource('admits.hl7')
    expect(screen.getByRole('button', { name: 'Validate' })).toBeEnabled()
  })

  it('checks the picked source against the target chosen for this run', async () => {
    renderWorkspace()
    await pickSource('admits.hl7')

    // The picker is seeded from settings (v2.6 + DEC) and overridden here — re-checking one source under a
    // second target is the whole activity, so the request must carry the choice rather than the setting. DEC is
    // defined over v2.6 only, so the v2.5.1 target carries no profile.
    fireEvent.click(screen.getByTestId('hl7-version-V251'))
    fireEvent.click(screen.getByRole('button', { name: 'Validate' }))

    await waitFor(() =>
      expect(Api.validateTemplate).toHaveBeenCalledWith('s1', { version: 'V251', profiles: [] }),
    )
  })

  it('renders the findings the check came back with', async () => {
    vi.mocked(Api.validateTemplate).mockResolvedValue({
      templateId: 's2',
      messageCount: 1,
      validationResults: [
        {
          messageIndex: 0,
          severity: 'Error',
          ruleName: 'RequiredField',
          segment: 'MSH',
          segmentOccurrence: 1,
          fieldIndex: 3,
          detail: 'MSH-3 is required.',
        },
      ],
    } as Awaited<ReturnType<typeof Api.validateTemplate>>)
    renderWorkspace()
    await pickSource('orders.hl7')

    fireEvent.click(screen.getByRole('button', { name: 'Validate' }))

    expect(await screen.findByText('MSH-3 is required.')).toBeInTheDocument()
    expect(screen.getByText('1 message checked')).toBeInTheDocument()
  })

  /**
   * A target the backend could not honour in full has to reach the screen.
   *
   * This is the defect the whole change is about, at the last place it can be lost: the verdict below renders
   * clean, and without the notice above it there is nothing to distinguish "conformant under DEC" from
   * "conformant under rather less than you asked for". The findings are asserted alongside it deliberately —
   * warning is *all* this does, and a notice that also changed the verdict would be a different bug.
   */
  it('surfaces a target the backend could not honour, without changing the verdict', async () => {
    vi.mocked(Api.validateTemplate).mockResolvedValue({
      templateId: 's1',
      messageCount: 2,
      validationResults: [],
      targetWarnings: [
        { kind: 'UnknownProfile', subject: 'pcd-not-a-profile', withinProfile: null },
      ],
    } as Awaited<ReturnType<typeof Api.validateTemplate>>)
    renderWorkspace()
    await pickSource('admits.hl7')

    fireEvent.click(screen.getByRole('button', { name: 'Validate' }))

    expect(await screen.findByTestId('target-warnings')).toHaveTextContent('pcd-not-a-profile')
    expect(screen.getByText('2 messages checked')).toBeInTheDocument()
  })

  it('shows no such notice when the target was honoured in full', async () => {
    renderWorkspace()
    await pickSource('admits.hl7')

    fireEvent.click(screen.getByRole('button', { name: 'Validate' }))

    expect(await screen.findByText('2 messages checked')).toBeInTheDocument()
    expect(screen.queryByTestId('target-warnings')).not.toBeInTheDocument()
  })

  /**
   * The stale-verdict trap: a verdict left on screen after the source changed reads as the new source's, and
   * looks entirely plausible while being about something else.
   */
  it('clears a failed check when another source is picked', async () => {
    vi.mocked(Api.validateTemplate).mockRejectedValueOnce(new Error('the source went away'))
    renderWorkspace()
    await pickSource('admits.hl7')
    fireEvent.click(screen.getByRole('button', { name: 'Validate' }))
    expect(await screen.findByText(/went away/)).toBeInTheDocument()

    await pickSource('orders.hl7')

    expect(screen.queryByText(/went away/)).not.toBeInTheDocument()
  })

  it('clears the previous verdict when another source is picked', async () => {
    renderWorkspace()
    await pickSource('admits.hl7')
    fireEvent.click(screen.getByRole('button', { name: 'Validate' }))
    expect(await screen.findByText('2 messages checked')).toBeInTheDocument()

    await pickSource('orders.hl7')

    expect(screen.queryByText('2 messages checked')).not.toBeInTheDocument()
    expect(screen.getByText(/Pick a source and choose/)).toBeInTheDocument()
  })

  /**
   * The same trap arriving late: clearing on the pick is not enough when the previous source's check is still on
   * its way, because its answer lands after the clear and fills the view back in under the new selection.
   */
  describe('when a check answers after another source was picked', () => {
    type Checked = Awaited<ReturnType<typeof Api.validateTemplate>>
    const verdictFor = (templateId: string, messageCount: number) =>
      ({ templateId, messageCount, validationResults: [], targetWarnings: [] }) as Checked

    it('shows nothing for the earlier source', async () => {
      const first = deferred<Checked>()
      vi.mocked(Api.validateTemplate).mockReturnValueOnce(first.promise)
      renderWorkspace()
      await pickSource('admits.hl7')
      fireEvent.click(screen.getByRole('button', { name: 'Validate' }))

      await pickSource('orders.hl7')
      await act(async () => first.resolve(verdictFor('s1', 2)))

      expect(screen.queryByText('2 messages checked')).not.toBeInTheDocument()
      expect(screen.getByText(/Pick a source and choose/)).toBeInTheDocument()
    })

    it('keeps the second source verdict when the first answers last', async () => {
      const first = deferred<Checked>()
      vi.mocked(Api.validateTemplate)
        .mockReturnValueOnce(first.promise)
        .mockResolvedValueOnce(verdictFor('s2', 1))
      renderWorkspace()
      await pickSource('admits.hl7')
      fireEvent.click(screen.getByRole('button', { name: 'Validate' }))
      await pickSource('orders.hl7')
      fireEvent.click(screen.getByRole('button', { name: 'Validate' }))
      expect(await screen.findByText('1 message checked')).toBeInTheDocument()

      await act(async () => first.resolve(verdictFor('s1', 2)))

      expect(screen.getByText('1 message checked')).toBeInTheDocument()
      expect(screen.queryByText('2 messages checked')).not.toBeInTheDocument()
    })

    it('does not report the earlier check failing', async () => {
      const first = deferred<Checked>()
      vi.mocked(Api.validateTemplate).mockReturnValueOnce(first.promise)
      renderWorkspace()
      await pickSource('admits.hl7')
      fireEvent.click(screen.getByRole('button', { name: 'Validate' }))

      await pickSource('orders.hl7')
      await act(async () => first.reject(new Error('the earlier source went away')))

      expect(screen.queryByText(/went away/)).not.toBeInTheDocument()
      expect(screen.queryByText('Validation failed.')).not.toBeInTheDocument()
    })

    it('keeps the second source failure when the first answers last', async () => {
      const first = deferred<Checked>()
      vi.mocked(Api.validateTemplate)
        .mockReturnValueOnce(first.promise)
        .mockRejectedValueOnce(new Error('the second source could not be read'))
      renderWorkspace()
      await pickSource('admits.hl7')
      fireEvent.click(screen.getByRole('button', { name: 'Validate' }))
      await pickSource('orders.hl7')
      fireEvent.click(screen.getByRole('button', { name: 'Validate' }))
      expect(await screen.findByText(/could not be read/)).toBeInTheDocument()

      await act(async () => first.resolve(verdictFor('s1', 2)))

      expect(screen.getByText(/could not be read/)).toBeInTheDocument()
    })
  })

  /**
   * The picker has to reach both calls, or the rollup measures compliance against whatever profile is default
   * and disagrees with the findings below it about the target.
   */
  it('summarises the set against the same target it checked against', async () => {
    renderWorkspace()
    await pickSource('admits.hl7')

    fireEvent.click(screen.getByTestId('hl7-version-V251'))
    fireEvent.click(screen.getByRole('button', { name: 'Validate' }))

    const target = { version: 'V251', profiles: [] }
    await waitFor(() => expect(Api.analyse).toHaveBeenCalledWith('s1', target))
    expect(Api.validateTemplate).toHaveBeenCalledWith('s1', target)
  })

  /**
   * A `ValidationResult` carries neither a message type nor a sender, so neither breakdown can be derived from
   * the findings — they are the whole reason the tab makes a second call. They render in two different panels:
   * message type in the rollup, devices in the device panel, which lists them all and marks the failing ones.
   */
  it('shows the breakdowns the per-message findings cannot supply', async () => {
    arrangeFiveMessagesAcrossTwoDevices()
    renderWorkspace()
    await pickSource('admits.hl7')

    fireEvent.click(screen.getByRole('button', { name: 'Validate' }))

    // Anchored to the rollup's table cell: a device row lists the types *that device* sends, so a loose text
    // match on the type finds both panels. Two legitimate appearances of one string, at two scopes.
    expect(await screen.findByRole('cell', { name: 'ADT^A01' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: /^DEVB\|FAC/ })).toHaveTextContent('non-conforming')
  })

  /**
   * The device names live in one place now. They were listed by the rollup before the device panel existed, and
   * two lists of the same fact are free to disagree — the panel's is strictly larger (every device, not only the
   * failing ones) and is the one that can be clicked.
   */
  it('does not list devices twice', async () => {
    arrangeFiveMessagesAcrossTwoDevices()
    renderWorkspace()
    await pickSource('admits.hl7')

    fireEvent.click(screen.getByRole('button', { name: 'Validate' }))

    expect(await screen.findAllByText('DEVB|FAC')).toHaveLength(1)
  })

  /**
   * The device view exists for this link, not for the table: a device row leads to that device's messages.
   *
   * The indices are absolute positions in the source, so DEVA's second message is at position 3, not 1. Renumbering them
   * per device is the position-versus-identity confusion `SourceMessageIndexTests` pins on the backend, and it
   * would open a real, wrong message rather than fail.
   */
  it('narrows the message strip to the device that was picked', async () => {
    arrangeFiveMessagesAcrossTwoDevices()
    renderWorkspace()
    await pickSource('admits.hl7')
    fireEvent.click(screen.getByRole('button', { name: 'Validate' }))

    fireEvent.click(await screen.findByRole('button', { name: /^DEVA\|FAC/ }))

    expect(await screen.findByTestId('open-message-0')).toBeInTheDocument()
    expect(screen.getByTestId('open-message-3')).toBeInTheDocument()
    expect(screen.queryByTestId('open-message-1')).not.toBeInTheDocument()
    expect(screen.queryByTestId('open-message-2')).not.toBeInTheDocument()
  })

  /**
   * The findings have to narrow with the strip. A findings table still listing every message would offer a click
   * through to a message the strip says is not in the selection — the panel contradicting itself, with each half
   * looking right on its own.
   */
  it('narrows the findings to the picked device as well as the strip', async () => {
    arrangeFiveMessagesAcrossTwoDevices([
      {
        messageIndex: 0,
        severity: 'Error',
        ruleName: 'RequiredField',
        segment: 'MSH',
        segmentOccurrence: 1,
        fieldIndex: 3,
        detail: 'DEVA first message is wrong.',
      },
      {
        messageIndex: 1,
        severity: 'Error',
        ruleName: 'RequiredField',
        segment: 'MSH',
        segmentOccurrence: 1,
        fieldIndex: 4,
        detail: 'DEVB message is wrong.',
      },
    ])
    renderWorkspace()
    await pickSource('admits.hl7')
    fireEvent.click(screen.getByRole('button', { name: 'Validate' }))
    expect(await screen.findByText('DEVB message is wrong.')).toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: /^DEVA\|FAC/ }))

    expect(screen.getByText('DEVA first message is wrong.')).toBeInTheDocument()
    expect(screen.queryByText('DEVB message is wrong.')).not.toBeInTheDocument()
  })

  it('restores the whole set when the device is deselected', async () => {
    arrangeFiveMessagesAcrossTwoDevices()
    renderWorkspace()
    await pickSource('admits.hl7')
    fireEvent.click(screen.getByRole('button', { name: 'Validate' }))
    const device = await screen.findByRole('button', { name: /^DEVA\|FAC/ })

    fireEvent.click(device)
    expect(screen.queryByTestId('open-message-1')).not.toBeInTheDocument()
    fireEvent.click(device)

    expect(screen.getByTestId('open-message-1')).toBeInTheDocument()
    expect(screen.getByTestId('open-message-2')).toBeInTheDocument()
  })

  it('opens the message a device row points at, by its absolute index', async () => {
    arrangeFiveMessagesAcrossTwoDevices()
    renderWorkspace()
    await pickSource('admits.hl7')
    fireEvent.click(screen.getByRole('button', { name: 'Validate' }))
    fireEvent.click(await screen.findByRole('button', { name: /^DEVA\|FAC/ }))

    fireEvent.click(await screen.findByTestId('open-message-3'))

    await waitFor(() => expect(Api.templateMessage).toHaveBeenCalledWith('s1', 3))
  })

  it('shows the picked device timing, and nothing before one is picked', async () => {
    arrangeFiveMessagesAcrossTwoDevices()
    renderWorkspace()
    await pickSource('admits.hl7')
    fireEvent.click(screen.getByRole('button', { name: 'Validate' }))
    expect(await screen.findByRole('button', { name: /^DEVA\|FAC/ })).toBeInTheDocument()
    expect(screen.queryByText(/Intervals/)).not.toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: /^DEVA\|FAC/ }))

    expect(screen.getByText(/Intervals/)).toBeInTheDocument()
    expect(screen.getByTestId('gap-median')).toHaveTextContent('4500')
    expect(screen.getByTestId('gap-p99')).toHaveTextContent('7930')
  })

  /**
   * The count divides gaps by the modal interval, so it means nothing for a device that is not periodic. Naming
   * the interval is what lets a reader see the premise and reject it — an unqualified "3 suspected missing" is a
   * conclusion presented as a measurement.
   */
  it('names the interval the suspected-missing count assumes', async () => {
    arrangeFiveMessagesAcrossTwoDevices()
    renderWorkspace()
    await pickSource('admits.hl7')
    fireEvent.click(screen.getByRole('button', { name: 'Validate' }))
    fireEvent.click(await screen.findByRole('button', { name: /^DEVA\|FAC/ }))

    expect(screen.getByTestId('suspected-missing')).toHaveTextContent('3')
    expect(screen.getByTestId('suspected-missing')).toHaveTextContent('1000')
  })

  /**
   * `GapReport.Empty` is all zeros — and a device whose messages share a timestamp measures exactly that, every
   * gap genuinely being 0ms. So "no data" cannot be read off the report; only the message count separates them,
   * and reading it off the values would report a real measurement as an absence.
   */
  it('distinguishes too few messages from genuinely zero gaps', async () => {
    vi.mocked(Api.analyse).mockResolvedValue({
      devices: [
        {
          deviceKey: 'LONE|FAC',
          messageCount: 1,
          first: '2026-01-01T12:00:00Z',
          last: '2026-01-01T12:00:00Z',
          typeBreakdown: { 'ADT^A01': 1 },
          messageIndices: [0],
          gaps: emptyGaps,
        },
        {
          deviceKey: 'BURST|FAC',
          messageCount: 5,
          first: '2026-01-01T12:00:00Z',
          last: '2026-01-01T12:00:00Z',
          typeBreakdown: { 'ADT^A01': 5 },
          messageIndices: [1, 2, 3, 4, 5],
          gaps: emptyGaps,
        },
      ],
      compliance: {
        pass: 6,
        fail: 0,
        byMessageType: {},
        violationsByRule: {},
        nonCompliantDevices: [],
      },
      totalMessages: 6,
    } as unknown as Awaited<ReturnType<typeof Api.analyse>>)
    renderWorkspace()
    await pickSource('admits.hl7')
    fireEvent.click(screen.getByRole('button', { name: 'Validate' }))

    fireEvent.click(await screen.findByRole('button', { name: /^LONE\|FAC/ }))
    expect(screen.getByText(/Not enough messages/)).toBeInTheDocument()

    // Same all-zero report, five messages: a real measurement, and it must not read as an absence.
    fireEvent.click(screen.getByRole('button', { name: /^BURST\|FAC/ }))
    expect(screen.queryByText(/Not enough messages/)).not.toBeInTheDocument()
    expect(screen.getByTestId('gap-median')).toHaveTextContent('0')
  })

  /**
   * The `0 errors` collision, guarded where a guard can actually reach it.
   *
   * The Generator→Validator smoke pair matches `/^0 errors?$/` inside the workspace panel, and a second match
   * fails it on strict mode — that is how the rollup's wording was settled. **It cannot see this panel**: the
   * timing view renders only once a device is picked, and the smoke flow never picks one. Planting the phrase
   * here and running `-Group smoke` passes, which makes that suite the wrong guard rather than a passing one.
   * So the assertion lives here, where the panel is on screen.
   */
  it('renders no text that would collide with the findings verdict', async () => {
    arrangeFiveMessagesAcrossTwoDevices()
    renderWorkspace()
    await pickSource('admits.hl7')
    fireEvent.click(screen.getByRole('button', { name: 'Validate' }))
    fireEvent.click(await screen.findByRole('button', { name: /^DEVB\|FAC/ }))

    // DEVB has no outliers and nothing suspected missing, so it is the case most likely to phrase a zero as an
    // error count. The findings panel's own "0 errors" is expected once; a second match is the failure.
    expect(screen.queryAllByText(/^0 errors?$/)).toHaveLength(1)
  })

  it('opens the message an outlier followed, by its source index', async () => {
    arrangeFiveMessagesAcrossTwoDevices()
    renderWorkspace()
    await pickSource('admits.hl7')
    fireEvent.click(screen.getByRole('button', { name: 'Validate' }))
    fireEvent.click(await screen.findByRole('button', { name: /^DEVA\|FAC/ }))

    // Labelled with the number the strip gives the same message — one-based, so source index 3 reads #4. The
    // label and the click resolve the same way; a label read straight off the position would say #2.
    expect(screen.getByTestId('outlier-0')).toHaveTextContent('#4')

    fireEvent.click(screen.getByTestId('outlier-0'))

    // Device position 1 resolves through messageIndices to source index 3 — a literal, and deliberately not the
    // position itself, so a panel that forgot to resolve fails here rather than opening a plausible wrong message.
    await waitFor(() => expect(Api.templateMessage).toHaveBeenCalledWith('s1', 3))
  })

  // The index strip's cap is guarded in `MessageSetResult.test.tsx` — it belongs to the shared panel, which the
  // Generator renders too, not to this tab.
  it('opens a message from the checked set', async () => {
    renderWorkspace()
    await pickSource('admits.hl7')
    fireEvent.click(screen.getByRole('button', { name: 'Validate' }))

    fireEvent.click(await screen.findByTestId('open-message-1'))

    await waitFor(() => expect(Api.templateMessage).toHaveBeenCalledWith('s1', 1))
  })
})

/**
 * A set whose messages name their profile in MSH-21 has told us what to check it against. The Validator offers
 * that target — one click to take it — and, when the setting says so, takes it without asking.
 */
describe('ValidatorWorkspace — the target a set claims', () => {
  const ipec = { version: 'V26', profiles: [{ profileId: 'pcd-ipec' }] }
  const row = (templateId: string, name: string, claimedTarget: unknown) => ({
    templateId,
    name,
    messageCount: 1,
    errorCount: 4,
    warningCount: 0,
    standard: { version: 'V26', profiles: [{ profileId: 'pcd-dec' }] },
    targetWarnings: [],
    claimedTarget,
  })
  const withSources = (...rows: ReturnType<typeof row>[]) =>
    vi
      .mocked(Api.listTemplates)
      .mockResolvedValueOnce(rows as unknown as Awaited<ReturnType<typeof Api.listTemplates>>)

  it('offers the target a source claims, and one click takes it', async () => {
    withSources(row('c1', 'pump.txt', ipec))
    renderWorkspace()
    await pickSource('pump.txt')

    expect(await screen.findByText('These messages claim HL7 v2.6 · IPEC.')).toBeInTheDocument()
    // An offer, not a switch: the picker still holds the default until the operator takes it.
    expect(screen.getByTestId('profile-pcd-ipec')).not.toBeChecked()

    fireEvent.click(screen.getByRole('button', { name: 'Use it' }))
    expect(screen.getByTestId('profile-pcd-ipec')).toBeChecked()
    expect(screen.queryByText(/These messages claim/)).not.toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: 'Validate' }))
    await waitFor(() => expect(Api.validateTemplate).toHaveBeenCalledWith('c1', ipec))
  })

  it('offers nothing when the claimed target is the one already chosen', async () => {
    withSources(row('c2', 'dec.txt', { version: 'V26', profiles: [{ profileId: 'pcd-dec' }] }))
    renderWorkspace()
    await pickSource('dec.txt')

    await screen.findByRole('button', { name: 'Validate' })
    expect(screen.queryByText(/These messages claim/)).not.toBeInTheDocument()
  })

  it('offers nothing for a source whose messages claim no target', async () => {
    withSources(row('c3', 'plain.hl7', null))
    renderWorkspace()
    await pickSource('plain.hl7')

    await screen.findByRole('button', { name: 'Validate' })
    expect(screen.queryByText(/These messages claim/)).not.toBeInTheDocument()
  })

  it('withdraws the offer when another source is picked', async () => {
    withSources(row('c1', 'pump.txt', ipec), row('c3', 'plain.hl7', null))
    renderWorkspace()
    await pickSource('pump.txt')
    expect(await screen.findByText(/These messages claim/)).toBeInTheDocument()

    await pickSource('plain.hl7')
    expect(screen.queryByText(/These messages claim/)).not.toBeInTheDocument()
  })

  it('takes the claimed target without asking when the setting says to, and says so', async () => {
    localStorage.setItem(
      'synapticlens.settings',
      JSON.stringify({ hl7: { validator: { applyClaimedTarget: true } } }),
    )
    withSources(row('c1', 'pump.txt', ipec))
    renderWorkspace()
    await pickSource('pump.txt')

    expect(
      await screen.findByText('Checking against the target these messages claim: HL7 v2.6 · IPEC.'),
    ).toBeInTheDocument()
    expect(screen.getByTestId('profile-pcd-ipec')).toBeChecked()
    expect(screen.queryByRole('button', { name: 'Use it' })).not.toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: 'Validate' }))
    await waitFor(() => expect(Api.validateTemplate).toHaveBeenCalledWith('c1', ipec))
  })
})
