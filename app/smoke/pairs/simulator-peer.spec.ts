import { test, expect } from '../fixtures/app.js'
import { CONTROL_IDS } from '../fixtures/messages.js'
import { startMllpPeer, type MllpPeer } from '../fixtures/mllpPeer.js'
import { openWorkspace } from '../drivers/workspace.js'
import { createStream, startStream, sentAcks, sentControlIds } from '../drivers/simulator.js'
import { loadFixtureSource } from '../drivers/sourceLibrary.js'
import { expectIdentitySurvives } from './pair.js'

/**
 * The Simulator against a consumer that shares no code with it.
 *
 * The Simulator↔Receiver flow is how the product is really used, but both ends share `MllpCodec` — so a
 * symmetric defect, both framing identically wrongly, would sail through it. This is the independent oracle:
 * the peer reimplements MLLP framing in a few bytes of `node:net` and reports what actually reached the socket.
 *
 * Deliberately *not* merged into the pair above. Two consumers of one producer is two partnerships, and the
 * whole point of the second is that it does not trust the first.
 */
test('a message set sent by the Simulator reaches an independent MLLP peer', async ({ app }) => {
  let peer: MllpPeer | undefined
  try {
    peer = await startMllpPeer()

    const pane = await openWorkspace(app.window, 'Simulator')
    await loadFixtureSource(pane)
    await createStream(pane, {
      name: 'smoke-peer',
      role: 'Client',
      host: '127.0.0.1',
      port: peer.port,
    })

    const listening = peer
    await expectIdentitySurvives({
      name: 'Simulator → independent MLLP peer',
      produce: async () => {
        await startStream(pane, 'smoke-peer')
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

    // And the app's *own* account of what it sent agrees with the peer's. Every other identity assertion in
    // this suite reads the far end, so a build that put the right bytes on the wire and rendered the wrong id
    // on screen passed all of them — the operator's view was simply never an oracle until the column existed.
    await expect.poll(() => sentControlIds(pane)).toEqual([...CONTROL_IDS])
  } finally {
    await peer?.close()
  }
})
