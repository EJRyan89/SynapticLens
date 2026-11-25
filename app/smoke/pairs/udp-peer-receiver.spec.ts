import { test, expect } from '../fixtures/app.js'
import { CONTROL_IDS, FIXTURE_HL7 } from '../fixtures/messages.js'
import { sendUdp } from '../fixtures/udpPeer.js'
import { backend, capturedControlIds, receivers, workspaceIdOf } from '../fixtures/api.js'
import { openWorkspace } from '../drivers/workspace.js'
import { boundPort, messagesShown, startReceiver } from '../drivers/receiver.js'
import { expectIdentitySurvives } from './pair.js'

/**
 * An independent UDP peer feeding the Receiver.
 *
 * The inbound half of the UDP contract, and the one where addressing matters: the Receiver's ACK has no
 * connection to travel down, so it goes back to the datagram's source address. Asserting on the acknowledged
 * ids rather than on arrivals is what makes that observable — a receiver that captured every message but replied
 * into the void would satisfy a count.
 */
test('messages sent by an independent UDP peer arrive intact at the Receiver', async ({ app }) => {
  const pane = await openWorkspace(app.window, 'Receiver')
  await startReceiver(pane, 'Udp')
  const port = await boundPort(pane, 'Udp')

  const api = await backend(app.window)
  const workspaceId = await workspaceIdOf(api, 'Receiver')

  // One datagram per message: `ParseFile` splits on MSH at a segment boundary, and the peer must not hand the
  // whole file over as a single datagram or the boundary would be the parser's job rather than the transport's.
  const messages = FIXTURE_HL7.split(/(?=MSH\|)/).filter((m) => m.length > 0)

  await expectIdentitySurvives({
    name: 'independent UDP peer → Receiver',
    produce: async () => {
      const acked = await sendUdp(port, messages)
      expect([...acked].sort()).toEqual([...CONTROL_IDS].sort())
      return CONTROL_IDS
    },
    observed: async () => {
      const [receiver] = await receivers(api, workspaceId)
      if (!receiver) {
        return []
      }
      return capturedControlIds(api, receiver.receiverId, receiver.messagesReceived)
    },
  })

  await expect.poll(() => messagesShown(pane)).toBe(CONTROL_IDS.length)
})
