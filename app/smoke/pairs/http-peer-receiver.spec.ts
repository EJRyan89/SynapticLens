import { test, expect } from '../fixtures/app.js'
import { CONTROL_IDS, FIXTURE_HL7 } from '../fixtures/messages.js'
import { postHttp } from '../fixtures/httpPeer.js'
import { backend, capturedControlIds, receivers, workspaceIdOf } from '../fixtures/api.js'
import { openWorkspace } from '../drivers/workspace.js'
import { boundPort, messagesShown, startReceiver } from '../drivers/receiver.js'
import { expectIdentitySurvives } from './pair.js'

/**
 * An independent HTTP peer POSTing to the Receiver, whose Server role runs on Kestrel.
 *
 * The assertion that matters is on the **response body**: `expectIdentitySurvives` proves the messages were
 * stored, and the ACK check proves each POST came back naming the message it answered. A receiver that returned
 * a bare 200 would pass the first and fail the second, which is the whole reason the ids are read rather than
 * counted.
 */
test('messages POSTed by an independent HTTP peer arrive intact at the Receiver', async ({
  app,
}) => {
  const pane = await openWorkspace(app.window, 'Receiver')
  await startReceiver(pane, 'Http')
  const port = await boundPort(pane, 'Http')

  const api = await backend(app.window)
  const workspaceId = await workspaceIdOf(api, 'Receiver')

  const messages = FIXTURE_HL7.split(/(?=MSH\|)/).filter((m) => m.length > 0)

  await expectIdentitySurvives({
    name: 'independent HTTP peer → Receiver',
    produce: async () => {
      // `/hl7` is TransportConfigForm's default path, which startReceiver leaves untouched.
      const acked = await postHttp(port, '/hl7', messages)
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
