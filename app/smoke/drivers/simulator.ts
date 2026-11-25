import type { Protocol } from '../../src/shared/transportDefaults.js'
import { label } from '../fixtures/labels.js'
import type { WorkspacePane } from './workspace.js'

/**
 * Drives the Simulator workspace through the UI.
 *
 * One driver per product component, so a pair is composed of two drivers rather than reimplementing either side.
 * Both Simulator flows (against the Receiver, and against the independent peer) share every step here — which is
 * `CLAUDE.md`'s parity rule applied to the suite: anything not specific to one partner lives above the flow.
 */

export type StreamConfig =
  | {
      readonly name: string
      readonly role: 'Client'
      readonly host: string
      readonly port: number
      /** Defaults to Tcp. UDP and HTTP render no role control; HTTP adds a path. */
      readonly protocol?: Protocol
      /** HTTP only — the form defaults it to `/hl7`, so pass one only to override. */
      readonly httpPath?: string
      /** Replay count; `0` is continuous. Defaults to 1 — see the note at the control below. */
      readonly loops?: number
    }
  /** Server role binds instead of dialling, so it takes no host — and port 0 lets the OS choose. */
  | {
      readonly name: string
      readonly role: 'Server'
      readonly port: number
      readonly protocol?: Protocol
      /** TLS. The certificate is chosen from the store dropdown by subject, not by thumbprint. */
      readonly tls?: TlsStreamConfig
      /** Replay count; `0` is continuous. Defaults to 1 — see the note at the control below. */
      readonly loops?: number
    }

/**
 * The encrypted half of a Server-role stream's configuration.
 *
 * `certSubject` rather than a thumbprint because that is what the operator sees: the dropdown renders
 * `subject — expiry`, so selecting by subject drives the control the way a person would, and a thumbprint would
 * mean matching on a value the UI never shows.
 */
interface TlsStreamConfig {
  readonly certSubject: string
  /** Demand a client certificate too, turning the flow into mTLS. */
  readonly requireClientCert?: boolean
}

/**
 * Fill in the new-stream form and create the stream.
 *
 * Timing is forced to Fixed Rate: both fixture messages carry the same MSH-7, so Timestamp Delta would derive a
 * zero gap between them and the flow would be asserting against whatever the scheduler does with that — a
 * different question from the one this suite asks.
 */
export async function createStream(pane: WorkspacePane, config: StreamConfig): Promise<void> {
  await pane.root.getByLabel(label('simulator', 'streamName')).fill(config.name)

  // `TransportConfigForm`'s fields carry the test ids directly; the pane scope is what makes them unique. (The
  // `sim-connection` id belongs to the *settings dialog*'s copy of this form, not to the workspace's.)
  const protocol = config.protocol ?? 'Tcp'
  await pane.root.getByTestId('protocol').selectOption(protocol)

  // Three fields are conditional, and filling an absent one fails on a locator that is genuinely not there
  // rather than merely slow. The role control renders for TCP only — for UDP and HTTP the workspace's own
  // seeded `Client` stands, which is exactly what `UdpTransport.OpenAsync` requires. The host renders for
  // Client only, since a Server binds rather than dials. The path renders for HTTP only.
  if (protocol === 'Tcp') {
    await pane.root.getByTestId('role').selectOption(config.role)
  }
  if (config.role === 'Client') {
    await pane.root.getByTestId('host').fill(config.host)
  }
  await pane.root.getByTestId('port').fill(String(config.port))

  if (protocol === 'Http' && config.role === 'Client' && config.httpPath) {
    await pane.root.getByTestId('httpPath').fill(config.httpPath)
  }

  // The TLS controls do not exist until "encrypted" is ticked, so the order here is load-bearing — filling the
  // certificate first would be filling a control that is genuinely not on screen.
  if (config.role === 'Server' && config.tls) {
    await pane.root.getByTestId('encrypted').check()

    // Found by the label the operator reads — the dropdown renders "<subject> — <expiry>" — and then selected
    // by the value behind it, because `selectOption` matches labels exactly and the expiry is not known here.
    // Going via the option element keeps the assertion that the certificate is *listed and named*, which
    // selecting a bare thumbprint would skip.
    const option = pane.root
      .getByTestId('serverCert')
      .locator('option')
      .filter({ hasText: config.tls.certSubject })
    await pane.root.getByTestId('serverCert').selectOption(await option.getAttribute('value'))

    if (config.tls.requireClientCert) {
      await pane.root.getByTestId('requireClientCert').check()
    }
  }

  await pane.root.getByLabel(label('simulator', 'timing')).selectOption('FixedRate')

  // One loop by default, explicitly. The form defaults to 0, which means *infinite* — and an endlessly
  // replaying stream makes the round-trip oracle unassertable: the consumer's set keeps growing, so "exactly
  // these ids arrived" can only ever be true for an instant. Both flows initially passed or hung on that timing
  // accident.
  //
  // A flow asserting on *status* rather than on identity wants the opposite and passes `loops: 0`. A finite
  // stream reaches `Complete` on its own, so the lifecycle controls end up racing the schedule they exist to
  // drive; a continuous one cannot reach it at all. Which shape a flow needs follows from what it asserts, so
  // it is the flow's to say.
  await pane.root.getByLabel(label('simulator', 'loops')).fill(String(config.loops ?? 1))

  await pane.root.getByRole('button', { name: label('simulator', 'createStream') }).click()

  await pane.root
    .locator('[role="button"], button')
    .filter({ hasText: config.name })
    .first()
    .waitFor()
}

/** Start the named stream via its row's Start control. */
export async function startStream(pane: WorkspacePane, streamName: string): Promise<void> {
  await streamRow(pane, streamName)
    .getByRole('button', { name: label('simulator', 'controls.start') })
    .click()
}

/** The stream's row, scoped so a second stream in the same workspace cannot be driven by accident. */
/** The catalog's "listening on :{{port}}" sentence as a pattern, with the port captured. */
function listeningOnPattern(): RegExp {
  const marker = '\0'
  const [before, after] = label('simulator', 'streams.listeningOn', { port: marker }).split(marker)
  const escape = (text: string) => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
  return new RegExp(`${escape(before ?? '')}([1-9]\\d*)${escape(after ?? '')}`)
}

function streamRow(pane: WorkspacePane, streamName: string) {
  return pane.root.locator('div').filter({ hasText: streamName }).last()
}

/**
 * The acknowledgement each sent message received, as the feed reports it — `AA`, `NoAck`, or an error code,
 * and `<code> (<n>!)` when the acknowledgement arrived but did not survive checking (see `ackFindingRules`).
 *
 * **This is the only place an ACK is observable**, hence the UI rather than the API:
 * `GET /api/streams/{id}/messages/{index}` returns no ack field, and adding one would be an `openapi.json`
 * change made for a test's benefit.
 *
 * Worth asserting because `SendResult.NoAck` is a *normal* outcome nothing complains about, so a transport
 * that stopped reading acknowledgements would look entirely healthy.
 *
 * The column is located by its **header**, matched against the app's own catalog — a fixed index would quietly
 * slide onto Bytes the day someone reorders `SENT_COLUMNS`.
 */
export async function sentAcks(pane: WorkspacePane): Promise<string[]> {
  return columnCells(pane, label('feed', 'columns.ack'))
}

/**
 * Every cell of the feed column headed <paramref name="header"/>, in row order.
 *
 * Shared by the ACK and control-id readers rather than written twice — the column-by-header lookup is the part
 * worth getting right once, and a second copy is what the duplication gate exists to stop.
 */
async function columnCells(pane: WorkspacePane, header: string): Promise<string[]> {
  const table = feedTable(pane)
  const headers = await table.getByRole('columnheader').allInnerTexts()
  const column = headers.findIndex((h) => h.trim() === header)
  if (column === -1) {
    throw new Error(`No "${header}" column in the feed: ${headers.join(', ')}`)
  }

  const rows = await table.locator('tbody tr').all()
  return Promise.all(rows.map((row) => row.locator('td').nth(column).innerText()))
}

/**
 * The feed: a `grid`, because its rows are things you open — the findings shown below the viewer are a plain
 * `table`, so the two roles keep them apart without depending on which rendered first. Every feed-reading helper
 * goes through this so the order of calls in a flow cannot matter.
 */
const feedTable = (pane: WorkspacePane) =>
  pane.root.getByRole('grid', { name: label('feed', 'gridLabel.sent') })

/**
 * The control ids the sent feed is showing, in row order.
 *
 * The app's *own* account of what it sent, which nothing here could see before the column existed: every
 * identity oracle in this suite reads the far end, so a build that put the right bytes on the wire and rendered
 * the wrong id on screen passed every flow. Located by header against the app's catalog for the same reason
 * `sentAcks` is — a fixed index slides onto the next column the day somebody reorders the registry.
 */
export async function sentControlIds(pane: WorkspacePane): Promise<string[]> {
  return columnCells(pane, label('feed', 'columns.controlId'))
}

/**
 * Open the first row of the sent feed, so the detail pane below it shows that message.
 *
 * Named for the feed rather than for a message id because the feed is what the operator clicks; the row's
 * identity is asserted separately by the round-trip oracles.
 */
export async function openFirstSentRow(pane: WorkspacePane): Promise<void> {
  await feedTable(pane).locator('tbody tr').first().click()
}

/**
 * The rule names the detail pane is reporting about the acknowledgement, e.g. `Required-Segment`.
 *
 * Rule names, not the prose beside them: a rule id is a published contract (`ValidationRules`), so asserting on
 * one says what is actually wrong, while asserting on a message would break the moment anybody reworded it.
 *
 * The findings are the pane's one `table` — the feed above is a `grid` and `MessageViewer` renders none. Empty
 * until a row is opened, since the panel renders only when there is something to report.
 */
export async function ackFindingRules(pane: WorkspacePane): Promise<string[]> {
  const rows = await pane.root.getByRole('table').locator('tbody tr').all()
  return Promise.all(rows.map((row) => row.locator('td').nth(2).innerText()))
}

/**
 * Press one of the row's lifecycle controls.
 *
 * The union above is the real declaration; the annotation restates it for the i18n gate, which reads source
 * text rather than types and so cannot see that `key` is already narrowed to three values. Namespace-qualified
 * because a smoke driver binds none — it names one per `label()` call — so an unprefixed key here would resolve
 * against `common` and be reported missing there.
 * i18n-keys: simulator:controls.pause simulator:controls.resume simulator:controls.stop
 */
const control = (pane: WorkspacePane, streamName: string, key: 'pause' | 'resume' | 'stop') =>
  streamRow(pane, streamName)
    .getByRole('button', { name: label('simulator', `controls.${key}`) })
    .click()

export const pauseStream = (pane: WorkspacePane, streamName: string): Promise<void> =>
  control(pane, streamName, 'pause')

export const resumeStream = (pane: WorkspacePane, streamName: string): Promise<void> =>
  control(pane, streamName, 'resume')

export const stopStream = (pane: WorkspacePane, streamName: string): Promise<void> =>
  control(pane, streamName, 'stop')

/**
 * The status the row is currently reporting, e.g. `Listening`, `Running`, `Stopped`.
 *
 * Read as text rather than derived from the backend, because the point of a UI-boundary suite is that the screen
 * agrees with reality — a stream that stopped without the row saying so is still a defect.
 */
export async function streamStatus(pane: WorkspacePane, streamName: string): Promise<string> {
  const match = /\[(\w+)\]/.exec(await streamRow(pane, streamName).innerText())
  return match?.[1] ?? ''
}

/**
 * The port a Server-role stream bound, read from its row.
 *
 * Waited for rather than read once: the row renders the configured port until the socket is actually up, and
 * `[1-9]\d*` is what makes this a wait for the *assigned* port rather than for the 0 that was asked for. This is
 * also the synchronisation point before dialling — the app is provably listening once this returns.
 */
export async function boundPort(pane: WorkspacePane, streamName: string): Promise<number> {
  // Matched on the whole "listening on" line from the catalog, not on any `:<digits>` in the row: a stream's row
  // also shows why it failed, and a reason such as "Could not connect to 127.0.0.1:9000; nothing answered after
  // several attempts." carries a port of its own that is not the one this stream bound.
  const line = streamRow(pane, streamName).getByText(listeningOnPattern())
  await line.waitFor()

  const match = listeningOnPattern().exec(await line.innerText())
  if (!match?.[1]) {
    throw new Error(`No bound port in the row for "${streamName}".`)
  }
  return Number(match[1])
}
