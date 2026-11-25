import { test, expect } from '../fixtures/app.js'
import { CONTROL_IDS } from '../fixtures/messages.js'
import { dialAndReceive } from '../fixtures/mllpPeer.js'
import { openWorkspace } from '../drivers/workspace.js'
import { boundPort, createStream, streamStatus, sentAcks } from '../drivers/simulator.js'
import { loadFixtureSource } from '../drivers/sourceLibrary.js'
import { backend, startStreamAndAwaitResponse, streamIdOf, workspaceIdOf } from '../fixtures/api.js'
import { expectIdentitySurvives } from './pair.js'

/**
 * A **Server-role** Simulator: the app binds and waits, the peer dials in.
 *
 * This is the path whose start once hung — `POST /api/streams/{id}/start` did not return until a peer connected,
 * and the peer needed the port that request was still holding. `StreamStatus.Listening` exists because of it.
 * Until now no flow reached this path, so that fix had no black-box cover at all and the plant for it could not
 * be performed.
 *
 * Role is decoupled from data direction here, which is the whole point: the Simulator is still the producer
 * while being the one that listens.
 */
test('a Server-role Simulator binds, reports Listening, and sends once a peer dials in', async ({
  app,
}) => {
  const pane = await openWorkspace(app.window, 'Simulator')
  await loadFixtureSource(pane)
  await createStream(pane, { name: 'smoke-server', role: 'Server', port: 0 })

  // Started through the API rather than the button, deliberately, because **the request coming back is the
  // assertion**. Clicking Start fires the request and returns immediately, and the row then updates from a
  // SignalR event — so a start that never responds is indistinguishable on screen from one that answered at
  // once. Verified rather than assumed: with the fix reverted, a click-driven version of this flow passed.
  // The Start *button* is covered by the Client-role flows, which share its code path.
  const api = await backend(app.window)
  const workspaceId = await workspaceIdOf(api, 'Simulator')
  const streamId = await streamIdOf(api, workspaceId, 'smoke-server')
  await startStreamAndAwaitResponse(api, streamId)

  // The two halves of the fix, asserted separately: the start returns with the stream *bound and waiting*, and
  // the port it bound is on screen. Before the fix there was no such state to observe — the request simply had
  // not come back.
  await expect.poll(() => streamStatus(pane, 'smoke-server')).toBe('Listening')
  const port = await boundPort(pane, 'smoke-server')

  const peer = await dialAndReceive(port)
  try {
    await expectIdentitySurvives({
      name: 'Server-role Simulator → dialling peer',
      // Already started above: a Server-role stream produces on connection, not on the start click, so the dial
      // is what sets it going. Returning the ids without acting is correct for this shape.
      produce: () => Promise.resolve(CONTROL_IDS),
      observed: () => Promise.resolve(peer.received()),
    })

    // The other half of the exchange. Identity above proves the messages *arrived*; this proves the app
    // read the acknowledgement back — a client that discarded ACKs entirely passed every flow here
    // until this was added, because `NoAck` is a normal outcome the product never complains about.
    // Whole-list equality, not "contains AA": one message acknowledged and one not is the case worth
    // catching, and a containment check would wave it through.
    await expect.poll(() => sentAcks(pane)).toEqual(CONTROL_IDS.map(() => 'AA'))

    // Connecting promotes it out of Listening — the transition the status model was added for.
    await expect.poll(() => streamStatus(pane, 'smoke-server')).not.toBe('Listening')
  } finally {
    await peer.close()
  }
})
