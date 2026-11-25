import { test, expect } from '../fixtures/app.js'
import { CONTROL_IDS, FIXTURE_HL7 } from '../fixtures/messages.js'
import { dialAndSend } from '../fixtures/mllpPeer.js'
import { backend, capturedControlIds, receivers, workspaceIdOf } from '../fixtures/api.js'
import { openWorkspace } from '../drivers/workspace.js'
import { boundPort, messagesShown, startReceiver } from '../drivers/receiver.js'
import { expectIdentitySurvives } from './pair.js'

/**
 * The independent peer as **producer**, feeding the Receiver.
 *
 * Every other flow drives the Receiver with the app's own Simulator, which shares `MllpCodec` with it — so the
 * symmetric-defect blind spot the peer closes on egress had no counterpart on ingress. This is that counterpart:
 * nothing on the sending side of this test shares a line of code with the app.
 *
 * It is also the first pair whose producer is not the app at all, which is the closest available check that
 * `pairs/pair.ts` is genuinely pair-agnostic — short of the Generator/Validator pair, still waiting on a UI.
 */
test('messages sent by an independent MLLP peer arrive intact at the Receiver', async ({ app }) => {
  const pane = await openWorkspace(app.window, 'Receiver')
  await startReceiver(pane)
  const port = await boundPort(pane)

  const api = await backend(app.window)
  const workspaceId = await workspaceIdOf(api, 'Receiver')

  // `ParseFile` splits on MSH at a segment boundary; the peer sends whole messages, so it needs them apart.
  const messages = FIXTURE_HL7.split(/(?=MSH\|)/).filter((m) => m.length > 0)

  await expectIdentitySurvives({
    name: 'independent MLLP peer → Receiver',
    produce: async () => {
      const acked = await dialAndSend(port, messages)
      // The ACKs are asserted here rather than left implicit: an acknowledgement carrying the wrong control id
      // is a real defect, and the identity oracle below would not see it — it reads what the receiver *stored*.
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

  // And the UI agrees with the backend it was reading.
  await expect.poll(() => messagesShown(pane)).toBe(CONTROL_IDS.length)
})
