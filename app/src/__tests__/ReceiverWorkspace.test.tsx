import { render, screen, fireEvent, waitFor, act, within } from '@testing-library/react'
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'

// Mock the workspace context + SignalR + API so the whole workspace renders and we can assert the
// Start All / Stop All wiring (status → predicate → API) at the integration seam.
vi.mock('../workspace/workspaceContext.js', () => ({
  useWorkspace: () => ({ workspaceId: 'w1' }),
}))
// Capture the received-message handler so we can prove it drives a (debounced) live refresh.
const recvHandlers: { messages?: () => void } = {}
vi.mock('../api/signalr.js', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/signalr.js')>()), // keep real trackSubscriptions
  onReceiverStatus: vi.fn(() => Promise.resolve(() => {})),
  onMessagesReceived: vi.fn((_ws: string, h: () => void) => {
    recvHandlers.messages = h
    return Promise.resolve(() => {})
  }),
}))
vi.mock('../api/http.js', () => ({
  Api: {
    listReceivers: vi.fn(() => Promise.resolve([])),
    // The feed's read-back on mount and on every connect: nothing held unless a test says so.
    receiverFeed: vi.fn(() => Promise.resolve([])),
    certificates: vi.fn(() => Promise.resolve([])),
    startAllReceivers: vi.fn(() => Promise.resolve()),
    stopAllReceivers: vi.fn(() => Promise.resolve()),
    startReceiver: vi.fn(() => Promise.resolve({ descriptor: {}, targetWarnings: [] })),
    startReceiverById: vi.fn(() => Promise.resolve()),
    stopReceiver: vi.fn(() => Promise.resolve()),
    reconfigureReceiver: vi.fn(() => Promise.resolve()),
    promoteCapture: vi.fn(() =>
      Promise.resolve({ sourceId: 's1', messageCount: 3, dropped: 0, targetWarnings: [] }),
    ),
  },
}))

import { Api } from '../api/http.js'
import ReceiverWorkspace from '../receiver/ReceiverWorkspace.jsx'
import { SettingsProvider } from '../settings/SettingsProvider.jsx'
import { REJECTED_LOADS } from '../test/rejectedLoads.js'

type Receivers = Awaited<ReturnType<typeof Api.listReceivers>>
const receiversWith = (...statuses: string[]): Receivers =>
  statuses.map((status, i) => ({
    receiverId: `r${i}`,
    protocol: 'Tcp',
    role: 'Server',
    port: 8000 + i,
    status,
    messagesReceived: 0,
    activeConnections: 0,
    failure: null,
    transport: { protocol: 'Tcp', role: 'Server', host: '', port: 8000 + i, framing: 'Mllp' },
    liveAnalysisEnabled: false,
  })) as unknown as Receivers

const renderWorkspace = () =>
  render(
    <SettingsProvider>
      <ReceiverWorkspace />
    </SettingsProvider>,
  )

beforeEach(() => {
  localStorage.clear()
  // Reset, not clear: clearing empties the calls but keeps whatever answer a test set, so a `mockResolvedValue` or
  // an unconsumed `mockRejectedValueOnce` would become the next test's answer. Resetting puts every double back to
  // the implementation its factory above gave it.
  vi.resetAllMocks()
})

// A first Receiver had a blank pane saying "Select a connection" with nothing to select, and never said where
// Start receiver would listen — the fact a newcomer most needs before pointing anything at it.
describe('ReceiverWorkspace — before the first receiver', () => {
  it('says where Start receiver will listen, and follows the form', async () => {
    renderWorkspace()

    expect(
      await screen.findByText(
        /No receivers yet\. Start receiver listens on TCP port 8000 on this machine only/,
      ),
    ).toBeInTheDocument()

    fireEvent.change(screen.getByTestId('port'), { target: { value: '9000' } })
    expect(screen.getByText(/TCP port 9000 on this machine only/)).toBeInTheDocument()
  })

  it('names the target each message is checked against, while it is checked', async () => {
    renderWorkspace()

    expect(
      await screen.findByText(/Each message is checked against HL7 v2\.6 · DEC/),
    ).toBeInTheDocument()

    fireEvent.click(screen.getByRole('checkbox', { name: 'Validate on receive' }))
    expect(screen.queryByText(/Each message is checked against/)).not.toBeInTheDocument()
  })
})

describe('ReceiverWorkspace — Start/Stop All integration', () => {
  it('shows both Start All and Stop All when receivers exist, and stops all on click', async () => {
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith('Listening'))
    renderWorkspace()

    fireEvent.click(await screen.findByRole('button', { name: 'Stop All' }))
    expect(Api.stopAllReceivers).toHaveBeenCalledWith('w1')
    // Both buttons are always offered while there's at least one receiver (no fragile per-state derivation).
    expect(screen.getByRole('button', { name: 'Start All' })).toBeInTheDocument()
    // the new-receiver form still defaults collapsed once a receiver is live
    expect(screen.getByRole('button', { name: 'New receiver' })).toHaveAttribute(
      'aria-expanded',
      'false',
    )
    // stopAllReceivers().then(refresh) re-fetches — wait so its setState flushes inside act.
    await waitFor(() => expect(Api.listReceivers).toHaveBeenCalledTimes(2))
  })

  it('leaves the config form expanded while receivers are stopped', async () => {
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith('Stopped'))
    renderWorkspace()

    expect(await screen.findByRole('button', { name: 'Start All' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Stop All' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'New receiver' })).toHaveAttribute(
      'aria-expanded',
      'true',
    )
  })

  it('hides both buttons when there are no receivers', async () => {
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith())
    renderWorkspace()

    await waitFor(() => expect(Api.listReceivers).toHaveBeenCalled())
    expect(screen.queryByRole('button', { name: 'Start All' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Stop All' })).not.toBeInTheDocument()
  })

  it('starts a receiver with the configured transport and UI sink', async () => {
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith()) // none -> config expanded
    renderWorkspace()

    fireEvent.click(await screen.findByRole('button', { name: 'Start receiver' }))

    await waitFor(() => expect(Api.startReceiver).toHaveBeenCalled())
    expect(Api.startReceiver).toHaveBeenCalledWith(
      'w1',
      expect.objectContaining({
        validateOnReceive: true, // default checkbox state
        sinks: expect.objectContaining({ filePath: null }),
      }),
    )
    // start() calls refresh() afterwards — wait for it so its setState flushes inside act.
    await waitFor(() => expect(Api.listReceivers).toHaveBeenCalledTimes(2))
  })

  it('re-fetches the receiver list on message activity so the counter stays live', async () => {
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith('Listening'))
    renderWorkspace()
    await waitFor(() => expect(Api.listReceivers).toHaveBeenCalledTimes(1)) // initial mount fetch

    // Message activity schedules a debounced refresh (ReceiverStatus alone wouldn't fire here).
    await act(async () => {
      recvHandlers.messages?.()
      recvHandlers.messages?.() // coalesced by the debounce
      await new Promise((r) => setTimeout(r, 600))
    })
    expect(Api.listReceivers).toHaveBeenCalledTimes(2) // one refresh, not two
  })

  it('edits a stopped receiver connection and reconfigures it in place', async () => {
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith('Stopped'))
    renderWorkspace()

    // Edit is enabled while stopped; opening it reveals the transport form, pre-filled. Scope to the edit
    // panel — the new-receiver config form (also expanded while stopped) has its own port field.
    fireEvent.click(await screen.findByRole('button', { name: 'Edit connection' }))
    const editForm = within(screen.getByTestId('edit-connection'))
    fireEvent.change(editForm.getByTestId('port'), { target: { value: '9100' } })
    fireEvent.click(editForm.getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(Api.reconfigureReceiver).toHaveBeenCalled())
    expect(Api.reconfigureReceiver).toHaveBeenCalledWith(
      'r0',
      expect.objectContaining({ port: 9100 }),
    )
  })

  it('disables connection editing while the receiver is listening', async () => {
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith('Listening'))
    renderWorkspace()
    expect(await screen.findByRole('button', { name: 'Edit connection' })).toBeDisabled()
  })

  /**
   * One lifecycle button per row, reading Start or Stop by state — the same shape as a stream card, so the
   * two directions of the pair do not teach two different sets of controls.
   */
  it('offers Start, and only Start, to a receiver that is not live', async () => {
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith('Stopped'))
    renderWorkspace()

    fireEvent.click(await screen.findByRole('button', { name: 'Start' }))
    expect(Api.startReceiverById).toHaveBeenCalledWith('r0')
    expect(screen.queryByRole('button', { name: 'Stop' })).not.toBeInTheDocument()
    // The row control re-fetches afterwards, through the shared control helper.
    await waitFor(() => expect(Api.listReceivers).toHaveBeenCalledTimes(2))
  })

  it('offers Stop, and only Stop, to a receiver that is listening', async () => {
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith('Listening'))
    renderWorkspace()

    fireEvent.click(await screen.findByRole('button', { name: 'Stop' }))
    expect(Api.stopReceiver).toHaveBeenCalledWith('r0')
    expect(screen.queryByRole('button', { name: 'Start' })).not.toBeInTheDocument()
    await waitFor(() => expect(Api.listReceivers).toHaveBeenCalledTimes(2))
  })

  it('promotes a capture under the selected conformance profile', async () => {
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith('Listening'))
    renderWorkspace()

    fireEvent.click(await screen.findByRole('button', { name: 'Save as source' }))
    // The promoted messages are re-validated under the user's standard (the default here).
    await waitFor(() =>
      expect(Api.promoteCapture).toHaveBeenCalledWith('r0', {
        version: 'V26',
        profiles: [{ profileId: 'pcd-dec' }],
      }),
    )
  })

  /**
   * Starting a receiver under a target that was not fully honoured says so.
   *
   * Worth its own case rather than folding into the promote one: starting raises no notice at all, so a panel
   * rendered only when a notice exists would show nothing here — which is exactly how this was first written.
   */
  it('says what the target could not honour when a receiver is started', async () => {
    vi.mocked(Api.startReceiver).mockResolvedValue({
      descriptor: {},
      targetWarnings: [
        { kind: 'ProfileNotDefinedOverVersion', subject: 'pcd-dec', requiredVersion: 'V26' },
      ],
    } as unknown as Awaited<ReturnType<typeof Api.startReceiver>>)
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith())
    renderWorkspace()

    fireEvent.click(await screen.findByRole('button', { name: 'Start receiver' }))

    expect(await screen.findByTestId('target-warnings')).toHaveTextContent('pcd-dec')
  })

  /**
   * A capture promoted under a target that was not fully honoured says so beside the success notice.
   *
   * The receiver takes its target from app-wide settings rather than a per-tab picker, so this is the shortfall
   * least likely to be noticed — and the promotion still succeeded, which is why it sits with the notice rather
   * than replacing it.
   */
  it('says what the target could not honour when a capture is promoted', async () => {
    vi.mocked(Api.promoteCapture).mockResolvedValue({
      sourceId: 's1',
      messageCount: 3,
      dropped: 0,
      targetWarnings: [
        { kind: 'ProfileNotDefinedOverVersion', subject: 'pcd-dec', requiredVersion: 'V26' },
      ],
    })
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith('Listening'))
    renderWorkspace()

    fireEvent.click(await screen.findByRole('button', { name: 'Save as source' }))

    expect(await screen.findByTestId('target-warnings')).toHaveTextContent('pcd-dec')
  })

  it('auto-selects the first receiver and selects another on click', async () => {
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith('Listening', 'Listening'))
    renderWorkspace()

    expect(await screen.findByRole('button', { name: /8000/ })).toHaveAttribute(
      'aria-pressed',
      'true',
    )
    fireEvent.click(screen.getByRole('button', { name: /8001/ }))
    expect(screen.getByRole('button', { name: /8001/ })).toHaveAttribute('aria-pressed', 'true')
    expect(screen.getByRole('button', { name: /8000/ })).toHaveAttribute('aria-pressed', 'false')
  })

  it('paints the selected receiver card from a token, not an alpha blend the contrast gate cannot see', async () => {
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith('Listening', 'Listening'))
    renderWorkspace()

    const selected = (await screen.findByRole('button', { name: /8000/ })).parentElement!
    expect(selected.className).toContain('bg-surface-selected')
    expect(selected.className).toContain('ring-accent')
    expect(selected.className).not.toMatch(/bg-accent\//)
    expect(screen.getByRole('button', { name: /8001/ }).parentElement!.className).not.toContain(
      'bg-surface-selected',
    )
  })
})

/**
 * A request that fails reaches the error line under the new-receiver form, in the catalogue's words.
 *
 * The Receiver half of the control contract the two workspaces share: without it, a start or a promotion whose
 * request failed looks exactly like one that worked — nothing said, and a list that does not change. A receiver
 * that cannot bind is *not* this case: it answers 200 with its reason on the row, which the row-reason cases below pin.
 */
describe('ReceiverWorkspace — a control whose request fails', () => {
  // Written so the catalogue would never say it, so a test passing on this text would mean the preference reversed.
  const refusal = (kind: string, params: Record<string, string> = {}) => ({
    response: { data: { kind, params, detail: 'SERVER ENGLISH' } },
  })

  it('says why a receiver could not be started', async () => {
    vi.mocked(Api.startReceiver).mockRejectedValueOnce(
      refusal('HostNotBindable', { host: 'example.com' }),
    )
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith())
    renderWorkspace()

    fireEvent.click(await screen.findByRole('button', { name: 'Start receiver' }))

    expect(await screen.findByText(/^Cannot listen on "example\.com"\./)).toBeInTheDocument()
    expect(screen.queryByText(/SERVER ENGLISH/)).not.toBeInTheDocument()
  })

  it("says the receiver tab's own word when the refusal gives no reason", async () => {
    vi.mocked(Api.startReceiver).mockRejectedValueOnce(REJECTED_LOADS.answeredWithoutReason.cause)
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith())
    renderWorkspace()

    fireEvent.click(await screen.findByRole('button', { name: 'Start receiver' }))

    // The receiver namespace's fallback, resolved: a raw `error` key would mean the wrong namespace was read.
    expect(await screen.findByText('Error')).toBeInTheDocument()
  })

  it('says why a capture could not be saved as a source, and announces no source', async () => {
    // Stopped, so the new-receiver form — and the error line inside it — is open without a click.
    vi.mocked(Api.promoteCapture).mockRejectedValueOnce(refusal('NothingToPromote'))
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith('Stopped'))
    renderWorkspace()

    fireEvent.click(await screen.findByRole('button', { name: 'Save as source' }))

    expect(
      await screen.findByText('Nothing has been captured yet, so there is no set to promote.'),
    ).toBeInTheDocument()
    expect(screen.queryByText(/as a source \(id/)).not.toBeInTheDocument()
  })
})

describe('capture rotation', () => {
  const captureField = () => screen.getByLabelText('Capture file path')

  it('hides the rotation limits until a capture file is set', async () => {
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith())
    renderWorkspace()
    await screen.findByRole('button', { name: 'Start receiver' })

    // Nothing to bound, so nothing to configure — three dead controls in front of every non-capturing
    // receiver is what rendering these unconditionally would cost.
    expect(screen.queryByLabelText('Max file (kB)')).not.toBeInTheDocument()

    fireEvent.change(captureField(), { target: { value: 'C:/cap/capture.hl7' } })

    expect(screen.getByLabelText('Max file (kB)')).toBeInTheDocument()
    expect(screen.getByLabelText('Max files')).toBeInTheDocument()
  })

  it('sends the rotation policy, converting the kB the form asks for into bytes', async () => {
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith())
    renderWorkspace()
    await screen.findByRole('button', { name: 'Start receiver' })

    fireEvent.change(captureField(), { target: { value: 'C:/cap/capture.hl7' } })
    fireEvent.change(screen.getByLabelText('Max file (kB)'), { target: { value: '64' } })
    fireEvent.change(screen.getByLabelText('Max files'), { target: { value: '5' } })
    fireEvent.change(screen.getByLabelText('When full'), { target: { value: 'StopCapturing' } })

    fireEvent.click(screen.getByRole('button', { name: 'Start receiver' }))

    await waitFor(() => expect(Api.startReceiver).toHaveBeenCalled())
    expect(Api.startReceiver).toHaveBeenCalledWith(
      'w1',
      expect.objectContaining({
        sinks: expect.objectContaining({
          // 64 kB, not 64 — the unit conversion is the part a wrong answer hides in, since both are plausible
          // numbers and nothing downstream would object to a 64-byte cap.
          rotation: { maxFileBytes: 65536, maxFiles: 5, whenFull: 'StopCapturing' },
        }),
      }),
    )
    await waitFor(() => expect(Api.listReceivers).toHaveBeenCalledTimes(2))
  })

  it('leaves rotation off when the limits are blank', async () => {
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith())
    renderWorkspace()
    await screen.findByRole('button', { name: 'Start receiver' })

    fireEvent.change(captureField(), { target: { value: 'C:/cap/capture.hl7' } })
    fireEvent.click(screen.getByRole('button', { name: 'Start receiver' }))

    await waitFor(() => expect(Api.startReceiver).toHaveBeenCalled())
    // Nulls, not zeroes: a zero-byte cap would roll on every message, which is the opposite of "no limit".
    expect(Api.startReceiver).toHaveBeenCalledWith(
      'w1',
      expect.objectContaining({
        sinks: expect.objectContaining({
          rotation: { maxFileBytes: null, maxFiles: null, whenFull: 'DropOldest' },
        }),
      }),
    )
    await waitFor(() => expect(Api.listReceivers).toHaveBeenCalledTimes(2))
  })

  it('takes a limit typed a keystroke at a time, and returns a cleared one to no limit', async () => {
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith())
    renderWorkspace()
    await screen.findByRole('button', { name: 'Start receiver' })

    fireEvent.change(captureField(), { target: { value: 'C:/cap/capture.hl7' } })
    const maxFileKb = screen.getByLabelText('Max file (kB)')
    for (const prefix of ['0', '0.', '0.5']) {
      fireEvent.change(maxFileKb, { target: { value: prefix } })
    }
    expect(maxFileKb).toHaveValue(0.5)
    const maxFiles = screen.getByLabelText('Max files')
    fireEvent.change(maxFiles, { target: { value: '3' } })
    fireEvent.change(maxFiles, { target: { value: '' } })
    fireEvent.blur(maxFiles)
    expect(maxFiles).toHaveDisplayValue('')

    fireEvent.click(screen.getByRole('button', { name: 'Start receiver' }))

    await waitFor(() => expect(Api.startReceiver).toHaveBeenCalled())
    expect(Api.startReceiver).toHaveBeenCalledWith(
      'w1',
      expect.objectContaining({
        sinks: expect.objectContaining({
          // Half a kilobyte is 512 bytes; the cleared count is null, which is no limit, not zero.
          rotation: { maxFileBytes: 512, maxFiles: null, whenFull: 'DropOldest' },
        }),
      }),
    )
    await waitFor(() => expect(Api.listReceivers).toHaveBeenCalledTimes(2))
  })

  // The signal that stops a filled capture being silent. A receiver whose capture stopped goes on receiving
  // and acknowledging perfectly, so this badge is the only place it shows.
  it('shows a warning on a receiver whose capture has filled up', async () => {
    const full = receiversWith('Listening')
    ;(full[0] as unknown as { capture: string }).capture = 'Full'
    vi.mocked(Api.listReceivers).mockResolvedValue(full)
    renderWorkspace()

    expect(await screen.findByText('Capture stopped — file limit reached')).toBeInTheDocument()
  })

  // The same signal for a capture that failed rather than filled: the receiver latches it and goes on
  // acknowledging, so without the badge the row reads as a healthy listener with an unexplained reason beside it.
  it('shows an error on a receiver whose capture has failed', async () => {
    const failed = receiversWith('Listening')
    ;(failed[0] as unknown as { capture: string }).capture = 'Failed'
    vi.mocked(Api.listReceivers).mockResolvedValue(failed)
    renderWorkspace()

    expect(
      await screen.findByText('Capture stopped — the capture file could not be written'),
    ).toBeInTheDocument()
    expect(screen.queryByText('Capture stopped — file limit reached')).not.toBeInTheDocument()
  })

  /**
   * The reason a receiver failed is held on the backend (`ReceiverDescriptor.failure`) and shown from the listing,
   * so it survives a refresh. The Simulator holds a stream's reason the same way — this pins the receiver's half of
   * that pair. A reason with no kind is the operating system's own text and is shown as written.
   */
  it("shows the operating system's reason on a receiver's row as written", async () => {
    const failed = receiversWith('Error')
    ;(failed[0] as unknown as { failure: unknown }).failure = {
      kind: null,
      params: {},
      detail: 'Only one usage of each socket address is normally permitted.',
    }
    vi.mocked(Api.listReceivers).mockResolvedValue(failed)
    renderWorkspace()

    expect(
      await screen.findByText(/Only one usage of each socket address is normally permitted\./),
    ).toBeInTheDocument()
  })

  it("names a failure this app wrote in the catalogue's words, not the server's English", async () => {
    const failed = receiversWith('Error')
    ;(failed[0] as unknown as { failure: unknown }).failure = {
      kind: 'HostNotBindable',
      params: { host: 'example.com' },
      detail: 'SERVER ENGLISH',
    }
    vi.mocked(Api.listReceivers).mockResolvedValue(failed)
    renderWorkspace()

    expect(await screen.findByText(/Cannot listen on "example\.com"/)).toBeInTheDocument()
    expect(screen.queryByText(/SERVER ENGLISH/)).not.toBeInTheDocument()
  })

  it('shows no capture warning on a receiver that is still writing', async () => {
    const writing = receiversWith('Listening')
    ;(writing[0] as unknown as { capture: string }).capture = 'Writing'
    vi.mocked(Api.listReceivers).mockResolvedValue(writing)
    renderWorkspace()
    await screen.findByText(/Listening/)

    expect(screen.queryByText('Capture stopped — file limit reached')).not.toBeInTheDocument()
  })
})

describe('ReceiverWorkspace — choosing a capture file', () => {
  afterEach(() => {
    // The bridge is a global: left behind, it would send every later test down the Electron path.
    delete window.synapticLens
  })

  it('labels the capture path visibly', async () => {
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith())
    renderWorkspace()

    const field = await screen.findByLabelText('Capture file path')
    expect(field).not.toHaveAttribute('aria-label')
    expect(screen.getByText('Capture file path')).toBeVisible()
  })

  it('offers no Browse button without the desktop bridge', async () => {
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith())
    renderWorkspace()

    await screen.findByLabelText('Capture file path')
    expect(screen.queryByRole('button', { name: 'Browse…' })).not.toBeInTheDocument()
  })

  it('fills the path from the native Save dialog, starting from what is already typed', async () => {
    const pickSaveFile = vi.fn(async () => '/captures/today.hl7')
    window.synapticLens = { pickSaveFile } as unknown as Window['synapticLens']
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith())
    renderWorkspace()

    const field = await screen.findByLabelText('Capture file path')
    fireEvent.change(field, { target: { value: '/captures/old.hl7' } })
    fireEvent.click(screen.getByRole('button', { name: 'Browse…' }))

    await waitFor(() => expect(field).toHaveValue('/captures/today.hl7'))
    expect(pickSaveFile).toHaveBeenCalledWith('/captures/old.hl7')
  })

  it('leaves the path alone when the dialog is cancelled', async () => {
    window.synapticLens = {
      pickSaveFile: vi.fn(async () => null),
    } as unknown as Window['synapticLens']
    vi.mocked(Api.listReceivers).mockResolvedValue(receiversWith())
    renderWorkspace()

    const field = await screen.findByLabelText('Capture file path')
    fireEvent.change(field, { target: { value: '/captures/keep.hl7' } })
    fireEvent.click(screen.getByRole('button', { name: 'Browse…' }))

    await waitFor(() => expect(window.synapticLens?.pickSaveFile).toHaveBeenCalled())
    expect(field).toHaveValue('/captures/keep.hl7')
  })
})
