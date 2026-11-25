import { label } from '../fixtures/labels.js'
import type { Protocol } from '../../src/shared/transportDefaults.js'
import type { WorkspacePane } from './workspace.js'

/**
 * Drives the Receiver workspace through the UI.
 *
 * The Simulator's partner. Kept symmetric with `simulator.ts` on purpose — the two components are two directions
 * of one capability, and a suite whose two halves diverged would hide exactly the asymmetries the parity rule in
 * `CLAUDE.md` exists to prevent.
 */

/**
 * Start a TCP Server-role receiver on an OS-assigned port.
 *
 * Port 0 rather than a fixed number: a hardcoded port is the classic source of "passes alone, fails in the suite"
 * and of collisions with whatever else is on the machine. The port that was actually bound is read back below.
 */
export async function startReceiver(
  pane: WorkspacePane,
  protocol: Protocol = 'Tcp',
): Promise<void> {
  // Field test ids come straight off `TransportConfigForm`; the pane scope is what makes them unique. (The
  // `recv-connection` id belongs to the *settings dialog*'s copy of this form, not to the workspace's.)
  await pane.root.getByTestId('protocol').selectOption(protocol)

  // The role control only renders for TCP, and that is correct rather than a gap: `ReceiverWorkspace` seeds
  // `role: 'Server'` into its own state, so a UDP or HTTP receiver is already a listener without being told.
  // Setting it unconditionally would fail on a control that is genuinely absent.
  if (protocol === 'Tcp') {
    await pane.root.getByTestId('role').selectOption('Server')
  }
  await pane.root.getByTestId('port').fill('0')

  await pane.root.getByRole('button', { name: label('receiver', 'startReceiver') }).click()
}

/** Bounded-capture settings, as the new-receiver form takes them. */
export interface CaptureConfig {
  /** The first capture file; rolled files are named beside it. */
  readonly path: string
  readonly maxFileKb: number
  readonly maxFiles: number
}

/**
 * Start a TCP Server-role receiver that captures to a bounded set of files.
 *
 * Separate from <see cref="startReceiver"/> rather than an optional argument on it, because the rotation
 * controls only exist once a capture path has been typed — so the order of the fills is load-bearing, and a
 * caller passing a path without one would be filling controls that are genuinely not on screen yet.
 */
export async function startCapturingReceiver(
  pane: WorkspacePane,
  capture: CaptureConfig,
): Promise<void> {
  await pane.root.getByTestId('protocol').selectOption('Tcp')
  await pane.root.getByTestId('role').selectOption('Server')
  await pane.root.getByTestId('port').fill('0')

  // The path first: the limits below do not render until there is one.
  await pane.root.getByLabel(label('receiver', 'captureFile')).fill(capture.path)
  await pane.root
    .getByLabel(label('receiver', 'rotation.maxFileKb'))
    .fill(String(capture.maxFileKb))
  await pane.root.getByLabel(label('receiver', 'rotation.maxFiles')).fill(String(capture.maxFiles))

  await pane.root.getByRole('button', { name: label('receiver', 'startReceiver') }).click()
}

/**
 * The port the receiver actually bound, read from its own row in the UI.
 *
 * `receiverLabel` renders `<protocol>/<role> :<port>`, and the row reports the port *in effect* — so once the
 * receiver is listening this is the OS-assigned value, not the configured 0.
 */
export async function boundPort(pane: WorkspacePane, protocol: Protocol = 'Tcp'): Promise<number> {
  // The label is the display acronym, not the enum token: `transportLabel` maps Tcp -> TCP, Udp -> UDP,
  // Http -> HTTP, so matching the enum spelling would find nothing. Keyed by protocol, because a hardcoded TCP
  // passes every flow that speaks TCP and is wrong for the other two.
  const shown = { Tcp: 'TCP', Udp: 'UDP', Http: 'HTTP' }[protocol]

  // Waited for, not read once: starting a receiver is a round trip plus a bind, and the row first renders the
  // *configured* port. `[1-9]\d*` is what makes this a wait for the assigned port rather than for the 0 we asked
  // for — the difference between a flow that synchronises and one that races.
  const portLine = pane.root.getByText(new RegExp(`${shown}/Server :[1-9]\\d*`))
  await portLine.waitFor()

  const match = new RegExp(`${shown}/Server :(\\d+)`).exec(await portLine.innerText())
  if (!match?.[1]) {
    throw new Error(`Receiver row matched "${shown}/Server :<port>" but the port did not parse.`)
  }
  return Number(match[1])
}

/** How many messages the UI says arrived — the on-screen half of the assertion. */
export async function messagesShown(pane: WorkspacePane): Promise<number> {
  // Guarded rather than reconstructed: building a regex out of the interpolated catalog string was less legible
  // than matching "<n> msgs" directly, but a silent catalog change would then read 0 forever. So assert the shape
  // and fail loudly if it moves.
  const stats = label('receiver', 'stats', { messages: 0, connections: 0 })
  if (!stats.includes('msgs')) {
    throw new Error(
      `receiver:stats no longer reads "<n> msgs" (now "${stats}") — update messagesShown.`,
    )
  }

  const match = /(\d+) msgs/.exec(await pane.root.innerText())
  return match?.[1] ? Number(match[1]) : 0
}

/**
 * What the pane says before the first receiver exists: what to do, and where Start receiver will listen. Found by
 * the sentence's fixed opening, so a caller can assert on the part that follows the form.
 */
export function noReceiversYet(pane: WorkspacePane) {
  return pane.root.getByText(label('receiver', 'noneYet').split('{{where}}')[0]!)
}

/**
 * Where a fresh TCP receiver listens, as `noReceiversYet` words it: the port the form holds, on this machine only —
 * which is what a listener with no host binds, and what a fresh form carries.
 */
export async function listensOnThisMachine(pane: WorkspacePane): Promise<string> {
  const port = await pane.root.getByTestId('port').inputValue()
  return label('receiver', 'listensOn.thisMachine', { protocol: 'TCP', port })
}
