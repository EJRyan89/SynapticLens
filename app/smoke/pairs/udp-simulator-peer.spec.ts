import { test, expect } from '../fixtures/app.js'
import { CONTROL_IDS } from '../fixtures/messages.js'
import { startUdpPeer, type UdpPeer } from '../fixtures/udpPeer.js'
import { openWorkspace } from '../drivers/workspace.js'
import { createStream, startStream, sentAcks } from '../drivers/simulator.js'
import { loadFixtureSource } from '../drivers/sourceLibrary.js'
import { expectIdentitySurvives } from './pair.js'

/**
 * The Simulator over **UDP**, into a peer that shares no code with it.
 *
 * A different wire contract from the TCP flows rather than a variation on them: a datagram carries its own
 * length, so there is no start block, no end block and no reassembly. `DatagramCodec` and this peer agree on
 * that independently, which is the only way to know the app is not simply consistent with itself.
 */
test('a message set sent by the Simulator over UDP reaches an independent peer', async ({
  app,
}) => {
  let peer: UdpPeer | undefined
  try {
    peer = await startUdpPeer()

    const pane = await openWorkspace(app.window, 'Simulator')
    await loadFixtureSource(pane)
    await createStream(pane, {
      name: 'smoke-udp',
      protocol: 'Udp',
      // Client is the workspace's own seeded role; the form renders no role control for UDP, and
      // `UdpTransport.OpenAsync` requires exactly this.
      role: 'Client',
      host: '127.0.0.1',
      port: peer.port,
    })

    const listening = peer
    await expectIdentitySurvives({
      name: 'Simulator → independent UDP peer',
      produce: async () => {
        await startStream(pane, 'smoke-udp')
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
