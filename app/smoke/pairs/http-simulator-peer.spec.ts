import { test, expect } from '../fixtures/app.js'
import { CONTROL_IDS } from '../fixtures/messages.js'
import { startHttpPeer, type HttpPeer } from '../fixtures/httpPeer.js'
import { openWorkspace } from '../drivers/workspace.js'
import { createStream, startStream, sentAcks } from '../drivers/simulator.js'
import { loadFixtureSource } from '../drivers/sourceLibrary.js'
import { expectIdentitySurvives } from './pair.js'

/**
 * The Simulator over **HTTP**, into a peer that shares no code with it.
 *
 * The contract under test is that a message is a POST body and the acknowledgement is the *response body* — not
 * the status code. The peer answers 200 with an ACK body, so an app that stopped acknowledging while still
 * returning 200 would be caught here and nowhere else.
 */
test('a message set sent by the Simulator over HTTP reaches an independent peer', async ({
  app,
}) => {
  let peer: HttpPeer | undefined
  try {
    peer = await startHttpPeer()

    const pane = await openWorkspace(app.window, 'Simulator')
    await loadFixtureSource(pane)
    await createStream(pane, {
      name: 'smoke-http',
      protocol: 'Http',
      role: 'Client',
      host: '127.0.0.1',
      port: peer.port,
    })

    const listening = peer
    await expectIdentitySurvives({
      name: 'Simulator → independent HTTP peer',
      produce: async () => {
        await startStream(pane, 'smoke-http')
        return CONTROL_IDS
      },
      observed: () => Promise.resolve(listening.received()),
    })

    // The other half of the exchange. Identity above proves the messages *arrived*; this proves the app
    // read the acknowledgement back — a client that discarded ACKs entirely passed every flow here
    // until this was added, because `NoAck` is a normal outcome the product never complains about.
    // Whole-list equality, not "contains AA": one message acknowledged and one not is the case worth
    // catching, and a containment check would wave it through.
    await expect.poll(() => sentAcks(pane)).toEqual(CONTROL_IDS.map(() => 'AA'))
  } finally {
    await peer?.close()
  }
})
