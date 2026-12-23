import { render, screen, fireEvent, waitFor, act, within } from '@testing-library/react'
import { describe, it, expect, vi, beforeEach } from 'vitest'

// Mock the workspace context + the heavy children's data sources so we can render the whole workspace
// and assert the Start All / Stop All wiring (status → predicate → API) at the integration seam.
vi.mock('../workspace/workspaceContext.js', () => ({
  useWorkspace: () => ({ workspaceId: 'w1' }),
}))
// Capture the stream-lifecycle handler so we can prove it drives a live refresh.
const simHandlers: { complete?: () => void; listening?: () => void; error?: () => void } = {}
vi.mock('../api/signalr.js', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/signalr.js')>()), // keep real trackSubscriptions
  onMessagesSent: vi.fn(() => Promise.resolve(() => {})),
  onSourcesChanged: vi.fn(() => Promise.resolve(() => {})),
  onStreamComplete: vi.fn((_ws: string, h: () => void) => {
    simHandlers.complete = h
    return Promise.resolve(() => {})
  }),
  onStreamError: vi.fn((_ws: string, h: () => void) => {
    simHandlers.error = h
    return Promise.resolve(() => {})
  }),
  onStreamListening: vi.fn((_ws: string, h: () => void) => {
    simHandlers.listening = h
    return Promise.resolve(() => {})
  }),
}))
vi.mock('../api/http.js', () => ({
  Api: {
    listStreams: vi.fn(() => Promise.resolve([])),
    // The feed's read-back on mount and on every connect: nothing held unless a test says so.
    streamFeed: vi.fn(() => Promise.resolve([])),
    listTemplates: vi.fn(() => Promise.resolve([])),
    listLibrary: vi.fn(() => Promise.resolve([])),
    certificates: vi.fn(() => Promise.resolve([])),
    startAllStreams: vi.fn(() => Promise.resolve()),
    stopAllStreams: vi.fn(() => Promise.resolve()),
    createStream: vi.fn(() =>
      Promise.resolve({
        descriptor: { streamId: 'stream-1' },
        substitutionWarnings: [],
        targetWarnings: [],
      }),
    ),
    connectStream: vi.fn(() => Promise.resolve()),
    scheduleStream: vi.fn(() => Promise.resolve({ warnings: [] })),
    deleteStream: vi.fn(() => Promise.resolve()),
    startStream: vi.fn(() => Promise.resolve()),
    pauseStream: vi.fn(() => Promise.resolve()),
    resumeStream: vi.fn(() => Promise.resolve()),
    stopStream: vi.fn(() => Promise.resolve()),
    changeStreamSource: vi.fn(() => Promise.resolve({ descriptor: {}, substitutionWarnings: [] })),
  },
}))

import { Api } from '../api/http.js'
import SimulatorWorkspace from '../simulator/SimulatorWorkspace.jsx'
import { SettingsProvider } from '../settings/SettingsProvider.jsx'

type Streams = Awaited<ReturnType<typeof Api.listStreams>>
const streamsWith = (...statuses: string[]): Streams =>
  statuses.map((status, i) => ({
    streamId: `s${i}`,
    name: `S${i}`,
    status,
    loopNumber: 0,
    transport: {
      protocol: 'Tcp',
      role: 'Client',
      host: '127.0.0.1',
      port: 8000 + i,
      framing: 'Mllp',
    },
  })) as unknown as Streams

/** A failed dial as the listing carries it: named, with the English the server would otherwise have shown. */
const connectFailed = {
  kind: 'ConnectFailed',
  params: { host: '127.0.0.1', port: '8000' },
  detail: 'SERVER ENGLISH',
}

const renderWorkspace = () =>
  render(
    <SettingsProvider>
      <SimulatorWorkspace />
    </SettingsProvider>,
  )

beforeEach(() => {
  localStorage.clear()
  vi.clearAllMocks()
})

describe('SimulatorWorkspace — before the first stream', () => {
  it('says how to make one instead of asking for a selection there is nothing to make', async () => {
    renderWorkspace()

    expect(
      await screen.findByText(/No streams yet\. Pick a source, say where to send it/),
    ).toBeInTheDocument()
    expect(screen.queryByText('Select a stream to view its messages')).not.toBeInTheDocument()
  })

  it('says nothing of the sort once there is a stream', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith('Idle'))
    renderWorkspace()

    expect(await screen.findByRole('button', { name: 'Start All' })).toBeInTheDocument()
    expect(screen.queryByText(/No streams yet/)).not.toBeInTheDocument()
  })

  it('names the target acknowledgements are checked against, while they are checked', async () => {
    renderWorkspace()

    expect(
      await screen.findByText(/Acknowledgements are checked against HL7 v2\.6 · DEC/),
    ).toBeInTheDocument()

    fireEvent.click(screen.getByRole('checkbox', { name: 'Validate acknowledgements' }))
    expect(screen.queryByText(/Acknowledgements are checked against/)).not.toBeInTheDocument()
  })
})

describe('SimulatorWorkspace — Start/Stop All integration', () => {
  it('shows both Start All and Stop All when streams exist, and stops all on click', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith('Running'))
    renderWorkspace()

    fireEvent.click(await screen.findByRole('button', { name: 'Stop All' }))
    expect(Api.stopAllStreams).toHaveBeenCalledWith('w1')
    // Both buttons are always offered while there's at least one stream (no fragile per-state derivation).
    expect(screen.getByRole('button', { name: 'Start All' })).toBeInTheDocument()
    // the new-stream form still defaults collapsed once a run is active
    expect(screen.getByRole('button', { name: 'New stream' })).toHaveAttribute(
      'aria-expanded',
      'false',
    )
  })

  it('leaves the config form expanded while streams are idle', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith('Idle'))
    renderWorkspace()

    expect(await screen.findByRole('button', { name: 'Start All' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Stop All' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'New stream' })).toHaveAttribute(
      'aria-expanded',
      'true',
    )
  })

  it('hides both buttons when there are no streams', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith())
    renderWorkspace()

    await waitFor(() => expect(Api.listStreams).toHaveBeenCalled())
    expect(screen.queryByRole('button', { name: 'Start All' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Stop All' })).not.toBeInTheDocument()
  })

  it('creates a stream: picks a source, then connects and schedules it', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith()) // no streams -> config expanded
    vi.mocked(Api.listTemplates).mockResolvedValue([
      { templateId: 't1', name: 'ADT', messageCount: 3, errorCount: 0, targetWarnings: [] },
    ] as unknown as Awaited<ReturnType<typeof Api.listTemplates>>)
    renderWorkspace()

    fireEvent.click(await screen.findByText('ADT')) // select the source
    fireEvent.click(screen.getByRole('button', { name: 'Create stream' }))

    await waitFor(() => expect(Api.scheduleStream).toHaveBeenCalled())
    expect(Api.createStream).toHaveBeenCalledWith({
      workspaceId: 'w1',
      templateId: 't1',
      name: 'stream',
      substitutions: [],
      validateAcks: true, // default checkbox state, matching the receiver's validate-on-receive
      freshControlIds: false, // replay is verbatim unless the operator asks for new control ids
      standard: expect.anything(),
    })
    expect(Api.connectStream).toHaveBeenCalledWith(
      'stream-1',
      expect.objectContaining({ protocol: 'Tcp' }),
    )
    expect(Api.scheduleStream).toHaveBeenCalledWith(
      'stream-1',
      expect.objectContaining({ mode: 'TimestampDelta' }),
    )
  })

  it('asks for a new control id on every send when that box is ticked', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith())
    vi.mocked(Api.listTemplates).mockResolvedValue([
      { templateId: 't1', name: 'ADT', messageCount: 3, errorCount: 0, targetWarnings: [] },
    ] as unknown as Awaited<ReturnType<typeof Api.listTemplates>>)
    renderWorkspace()

    fireEvent.click(await screen.findByText('ADT'))
    fireEvent.click(screen.getByRole('checkbox', { name: 'New control ID (MSH-10) on every send' }))
    fireEvent.click(screen.getByRole('button', { name: 'Create stream' }))

    await waitFor(() => expect(Api.createStream).toHaveBeenCalled())
    expect(Api.createStream).toHaveBeenCalledWith(
      expect.objectContaining({ freshControlIds: true }),
    )
  })

  /**
   * A substitution that was skipped says so, naming the messages it missed.
   *
   * The response has carried these since substitutions existed and this tab rendered none of them, so a path
   * that silently did nothing looked exactly like one that worked — the case `CLAUDE.md` says must be surfaced.
   * Listed per message rather than grouped by path, because these messages come from a file and genuinely
   * differ: which ones were skipped is the information.
   */
  it('lists substitutions that were not applied, per message', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith())
    vi.mocked(Api.listTemplates).mockResolvedValue([
      { templateId: 't1', name: 'ADT', messageCount: 3, errorCount: 0, targetWarnings: [] },
    ] as unknown as Awaited<ReturnType<typeof Api.listTemplates>>)
    vi.mocked(Api.createStream).mockResolvedValue({
      descriptor: { streamId: 'stream-1' },
      substitutionWarnings: [
        { messageIndex: 0, path: 'PV1.3', detail: 'not present in message 0; skipped' },
        { messageIndex: 2, path: 'PV1.3', detail: 'not present in message 2; skipped' },
      ],
      targetWarnings: [],
    } as unknown as Awaited<ReturnType<typeof Api.createStream>>)
    renderWorkspace()

    fireEvent.click(await screen.findByText('ADT'))
    fireEvent.click(screen.getByRole('button', { name: 'Create stream' }))

    const warnings = await screen.findByTestId('substitution-warnings')
    // One row per message, each carrying the backend's own account of which message was missed — the row does
    // not number the message itself, since the detail already does and two numberings disagreed.
    expect(warnings).toHaveTextContent('PV1.3 — not present in message 0')
    expect(warnings).toHaveTextContent('PV1.3 — not present in message 2')
    expect(warnings.querySelectorAll('li')).toHaveLength(2)
  })

  /** And a target the build could not fully honour is reported the same way every other action reports it. */
  it('reports what the conformance target could not honour when a stream is created', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith())
    vi.mocked(Api.listTemplates).mockResolvedValue([
      { templateId: 't1', name: 'ADT', messageCount: 3, errorCount: 0, targetWarnings: [] },
    ] as unknown as Awaited<ReturnType<typeof Api.listTemplates>>)
    vi.mocked(Api.createStream).mockResolvedValue({
      descriptor: { streamId: 'stream-1' },
      substitutionWarnings: [],
      targetWarnings: [
        { kind: 'ProfileNotDefinedOverVersion', subject: 'pcd-dec', requiredVersion: 'V26' },
      ],
    } as unknown as Awaited<ReturnType<typeof Api.createStream>>)
    renderWorkspace()

    fireEvent.click(await screen.findByText('ADT'))
    fireEvent.click(screen.getByRole('button', { name: 'Create stream' }))

    expect(await screen.findByTestId('target-warnings')).toHaveTextContent('pcd-dec')
  })

  /**
   * The library belongs to the stream being configured, not to the tab — so it folds away with the form.
   */
  it('keeps the source library inside the new-stream form', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith())
    vi.mocked(Api.listTemplates).mockResolvedValue([
      { templateId: 't1', name: 'ADT', messageCount: 3, errorCount: 0, targetWarnings: [] },
    ] as unknown as Awaited<ReturnType<typeof Api.listTemplates>>)
    const { unmount } = renderWorkspace()

    expect(await screen.findByText('Sources')).toBeInTheDocument()
    unmount()

    // A running stream collapses the form, and the library goes with it rather than staying behind.
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith('Running'))
    renderWorkspace()

    await screen.findByRole('button', { name: 'Start All' })
    expect(screen.queryByText('Sources')).not.toBeInTheDocument()
  })

  it('repoints a stopped stream at a different source', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith('Stopped'))
    vi.mocked(Api.listTemplates).mockResolvedValue([
      { templateId: 't1', name: 'ADT', messageCount: 3, errorCount: 0, targetWarnings: [] },
    ] as unknown as Awaited<ReturnType<typeof Api.listTemplates>>)
    renderWorkspace()

    fireEvent.click(await screen.findByRole('button', { name: 'Edit connection' }))

    // Opening an edit folds the new-stream form away, so exactly one library is on screen — the edit's own.
    // Without that, this click would be ambiguous, which is the assertion doing double duty.
    fireEvent.click(await screen.findByText('ADT'))

    await waitFor(() =>
      expect(Api.changeStreamSource).toHaveBeenCalledWith('s0', {
        templateId: 't1',
        // Not carried over: they are paths into the source being replaced.
        substitutions: null,
      }),
    )
  })

  it('clears the stale "pick a source first" error once a source is selected', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith())
    vi.mocked(Api.listTemplates).mockResolvedValue([
      { templateId: 't1', name: 'ADT', messageCount: 3, errorCount: 0, targetWarnings: [] },
    ] as unknown as Awaited<ReturnType<typeof Api.listTemplates>>)
    renderWorkspace()

    // Submit with nothing selected → complaint appears.
    fireEvent.click(await screen.findByRole('button', { name: 'Create stream' }))
    expect(await screen.findByText('Pick a source first.')).toBeInTheDocument()

    // Fixing the cause clears it, rather than leaving it up until the next submit.
    fireEvent.click(screen.getByText('ADT'))
    expect(screen.queryByText('Pick a source first.')).not.toBeInTheDocument()
  })

  it('defaults a single-message source to Fixed Rate timing', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith())
    vi.mocked(Api.listTemplates).mockResolvedValue([
      { templateId: 't1', name: 'ORU', messageCount: 1, errorCount: 0, targetWarnings: [] },
    ] as unknown as Awaited<ReturnType<typeof Api.listTemplates>>)
    renderWorkspace()

    fireEvent.click(await screen.findByText('ORU'))
    fireEvent.click(screen.getByRole('button', { name: 'Create stream' }))

    await waitFor(() => expect(Api.scheduleStream).toHaveBeenCalled())
    expect(Api.scheduleStream).toHaveBeenCalledWith(
      'stream-1',
      expect.objectContaining({ mode: 'FixedRate' }),
    )
  })

  it('rolls back the stream when scheduling returns a blocking error', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith())
    vi.mocked(Api.listTemplates).mockResolvedValue([
      { templateId: 't1', name: 'ADT', messageCount: 3, errorCount: 0, targetWarnings: [] },
    ] as unknown as Awaited<ReturnType<typeof Api.listTemplates>>)
    vi.mocked(Api.scheduleStream).mockResolvedValue({
      warnings: [{ severity: 'Error', message: 'no timing' }],
    } as unknown as Awaited<ReturnType<typeof Api.scheduleStream>>)
    renderWorkspace()

    fireEvent.click(await screen.findByText('ADT'))
    fireEvent.click(screen.getByRole('button', { name: 'Create stream' }))

    await waitFor(() => expect(Api.deleteStream).toHaveBeenCalledWith('stream-1'))
    expect(await screen.findByText(/no timing/)).toBeInTheDocument()
  })

  it('edits an idle stream connection and re-connects it', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith('Idle'))
    renderWorkspace()

    // Scope to the edit panel — the new-stream config form (expanded while idle) also has a port field.
    fireEvent.click(await screen.findByRole('button', { name: 'Edit connection' }))
    const editForm = within(screen.getByTestId('edit-connection'))
    fireEvent.change(editForm.getByTestId('port'), { target: { value: '9200' } })
    fireEvent.click(editForm.getByRole('button', { name: 'Save' }))

    await waitFor(() =>
      expect(Api.connectStream).toHaveBeenCalledWith('s0', expect.objectContaining({ port: 9200 })),
    )
  })

  it('disables connection editing while a stream is running', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith('Running'))
    renderWorkspace()
    expect(await screen.findByRole('button', { name: 'Edit connection' })).toBeDisabled()
  })

  it('deletes a stream from its panel control', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith('Idle'))
    renderWorkspace()

    fireEvent.click(await screen.findByRole('button', { name: 'Delete stream' }))
    expect(Api.deleteStream).toHaveBeenCalledWith('s0')
  })

  it('auto-selects the first stream for the single-stream feed', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith('Idle', 'Idle'))
    renderWorkspace()

    expect(await screen.findByRole('button', { name: /S0/ })).toHaveAttribute(
      'aria-pressed',
      'true',
    )
    expect(screen.getByRole('button', { name: /S1/ })).toHaveAttribute('aria-pressed', 'false')
  })

  it('selects a stream when its row is clicked', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith('Idle', 'Idle'))
    renderWorkspace()

    fireEvent.click(await screen.findByRole('button', { name: /S1/ }))
    expect(screen.getByRole('button', { name: /S1/ })).toHaveAttribute('aria-pressed', 'true')
    expect(screen.getByRole('button', { name: /S0/ })).toHaveAttribute('aria-pressed', 'false')
  })

  it('paints the selected stream card from a token, not an alpha blend the contrast gate cannot see', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith('Idle', 'Idle'))
    renderWorkspace()

    const selected = (await screen.findByRole('button', { name: /S0/ })).parentElement!
    expect(selected.className).toContain('bg-surface-selected')
    expect(selected.className).toContain('ring-accent')
    expect(selected.className).not.toMatch(/bg-accent\//)
    expect(screen.getByRole('button', { name: /S1/ }).parentElement!.className).not.toContain(
      'bg-surface-selected',
    )
  })

  it('re-fetches the stream list on a lifecycle event so status/loop stay live', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith('Running'))
    renderWorkspace()

    await waitFor(() => expect(Api.listStreams).toHaveBeenCalledTimes(1)) // initial mount fetch
    await act(async () => {
      simHandlers.complete?.() // StreamComplete → refresh
    })
    await waitFor(() => expect(Api.listStreams).toHaveBeenCalledTimes(2))
  })

  it('re-fetches when a Server-role stream announces the port it is listening on', async () => {
    // Starting such a stream does not return until a peer connects, so this event is the only thing that fires
    // while the operator is still waiting to be told where to dial. Without the refetch the port never appears.
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith('Idle'))
    renderWorkspace()

    await waitFor(() => expect(Api.listStreams).toHaveBeenCalledTimes(1))
    await act(async () => {
      simHandlers.listening?.()
    })
    await waitFor(() => expect(Api.listStreams).toHaveBeenCalledTimes(2))
  })

  it('shows the bound port of a stream that is listening, and nothing for one that is not', async () => {
    const listening = streamsWith('Idle')
    ;(listening[0] as unknown as { boundPort: number }).boundPort = 54321
    vi.mocked(Api.listStreams).mockResolvedValue(listening)
    renderWorkspace()

    expect(await screen.findByText(/Listening on :54321/)).toBeInTheDocument()

    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith('Idle'))
    await act(async () => {
      simHandlers.complete?.()
    })
    await waitFor(() => expect(screen.queryByText(/Listening on :/)).not.toBeInTheDocument())
  })

  /**
   * Why a stream failed is held on the backend (`StreamDescriptor.failure`) and shown from the listing, the same way
   * a receiver's is — so it survives a refresh, and the two halves of the Simulator ⇄ Receiver pair keep the fact
   * in one kind of place. A failed Client dial is the case that needs it most: the stream ends `Stopped`, not
   * `Error`, and its start answers a 500 problem with no `detail`, so the error line shows only the fallback and
   * the row is the only place the reason sits beside its stream.
   */
  it("shows why a stream failed on its row, in the catalogue's words", async () => {
    // The server's English is deliberately nothing the catalogue would say, so this cannot pass with the
    // preference reversed.
    const failed = streamsWith('Stopped')
    ;(failed[0] as unknown as { failure: unknown }).failure = connectFailed
    vi.mocked(Api.listStreams).mockResolvedValue(failed)
    renderWorkspace()

    expect(await screen.findByText(/Could not connect to 127\.0\.0\.1:8000;/)).toBeInTheDocument()
    expect(screen.queryByText(/SERVER ENGLISH/)).not.toBeInTheDocument()
  })

  it('refreshes on StreamError, so the reason appears without any other action', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith('Running'))
    renderWorkspace()
    await waitFor(() => expect(Api.listStreams).toHaveBeenCalledTimes(1))

    const failed = streamsWith('Error')
    // The operating system's own text: no kind, so it is shown as written.
    ;(failed[0] as unknown as { failure: unknown }).failure = {
      kind: null,
      params: {},
      detail: 'An existing connection was forcibly closed.',
    }
    vi.mocked(Api.listStreams).mockResolvedValue(failed)
    await act(async () => {
      simHandlers.error?.()
    })

    expect(
      await screen.findByText('An existing connection was forcibly closed.'),
    ).toBeInTheDocument()
  })

  it('drops the reason once the listing no longer carries one', async () => {
    // The backend clears it when the stream is started again or stopped; the row follows the listing.
    const failed = streamsWith('Stopped')
    ;(failed[0] as unknown as { failure: unknown }).failure = connectFailed
    vi.mocked(Api.listStreams).mockResolvedValue(failed)
    renderWorkspace()
    await screen.findByText(/Could not connect/)

    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith('Running'))
    await act(async () => {
      simHandlers.complete?.()
    })

    await waitFor(() => expect(screen.queryByText(/Could not connect/)).not.toBeInTheDocument())
  })
})

describe('SimulatorWorkspace — the new-stream form', () => {
  const oneSource = () =>
    vi
      .mocked(Api.listTemplates)
      .mockResolvedValue([
        { templateId: 't1', name: 'ADT', messageCount: 3, errorCount: 0, targetWarnings: [] },
      ] as unknown as Awaited<ReturnType<typeof Api.listTemplates>>)

  /**
   * The reported bug: `parseFloat(v) || 1` rewrote the `0` of `0.5` to `1` as it was typed, so a rate below
   * one hertz could not be entered from the keyboard and `0.5` arrived as `10.5`. Typed a prefix at a time.
   */
  it('schedules a rate and a speed below one exactly as typed', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith())
    oneSource()
    renderWorkspace()

    fireEvent.click(await screen.findByText('ADT'))
    fireEvent.change(screen.getByLabelText('Timing'), { target: { value: 'FixedRate' } })
    const rate = screen.getByLabelText('Rate (Hz)')
    for (const prefix of ['', '0', '0.', '0.5']) {
      fireEvent.change(rate, { target: { value: prefix } })
    }
    const speed = screen.getByLabelText('Speed×')
    for (const prefix of ['', '0', '0.2', '0.25']) {
      fireEvent.change(speed, { target: { value: prefix } })
    }
    fireEvent.click(screen.getByRole('button', { name: 'Create stream' }))

    await waitFor(() => expect(Api.scheduleStream).toHaveBeenCalled())
    expect(Api.scheduleStream).toHaveBeenCalledWith(
      'stream-1',
      expect.objectContaining({ mode: 'FixedRate', fixedRateHz: 0.5, speedMultiplier: 0.25 }),
    )
  })

  it('offers a rate only in Fixed Rate timing, where it has an effect', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith())
    renderWorkspace()

    const timing = await screen.findByLabelText('Timing')
    expect(timing).toHaveValue('TimestampDelta')
    expect(screen.queryByLabelText('Rate (Hz)')).not.toBeInTheDocument()

    fireEvent.change(timing, { target: { value: 'FixedRate' } })
    expect(screen.getByLabelText('Rate (Hz)')).toBeInTheDocument()
  })

  /** An aria-label alone names a field for a screen reader and leaves everyone else guessing. */
  it('labels the stream name and substitution fields visibly', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith())
    renderWorkspace()

    for (const label of ['Stream name', 'Substitution path', 'Substitution value']) {
      const field = await screen.findByLabelText(label)
      expect(field).not.toHaveAttribute('aria-label')
      expect(screen.getByText(label)).toBeVisible()
    }
  })
})

describe('SimulatorWorkspace — lifecycle controls follow the stream', () => {
  /** The stream card's own control row, so the Start All / Stop All bar above it cannot answer for it. */
  const card = async () =>
    within((await screen.findByRole('button', { name: 'Delete stream' })).parentElement!)

  it('offers Start, and a disabled Stop, to a stream that is not running', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith('Complete'))
    renderWorkspace()
    const c = await card()

    fireEvent.click(c.getByRole('button', { name: 'Start' }))
    expect(Api.startStream).toHaveBeenCalledWith('s0')
    expect(c.getByRole('button', { name: 'Stop' })).toBeDisabled()
    expect(c.queryByRole('button', { name: 'Pause' })).not.toBeInTheDocument()
    expect(c.queryByRole('button', { name: 'Resume' })).not.toBeInTheDocument()
  })

  it('offers Pause and Stop to a running stream, and no Start', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith('Running'))
    renderWorkspace()
    const c = await card()

    fireEvent.click(c.getByRole('button', { name: 'Pause' }))
    expect(Api.pauseStream).toHaveBeenCalledWith('s0')
    fireEvent.click(c.getByRole('button', { name: 'Stop' }))
    expect(Api.stopStream).toHaveBeenCalledWith('s0')
    expect(c.queryByRole('button', { name: 'Start' })).not.toBeInTheDocument()
  })

  it('offers Resume to a paused stream', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith('Paused'))
    renderWorkspace()
    const c = await card()

    fireEvent.click(c.getByRole('button', { name: 'Resume' }))
    expect(Api.resumeStream).toHaveBeenCalledWith('s0')
    expect(c.queryByRole('button', { name: 'Pause' })).not.toBeInTheDocument()
  })

  it('disables Start on a stream already listening for a peer, and lets it be stopped', async () => {
    vi.mocked(Api.listStreams).mockResolvedValue(streamsWith('Listening'))
    renderWorkspace()
    const c = await card()

    expect(c.getByRole('button', { name: 'Start' })).toBeDisabled()
    expect(c.getByRole('button', { name: 'Stop' })).toBeEnabled()
  })
})
