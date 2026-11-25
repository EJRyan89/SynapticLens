import { test, expect } from '../fixtures/app.js'
import { CONTROL_IDS } from '../fixtures/messages.js'
import { backend, capturedControlIds, receivers, workspaceIdOf } from '../fixtures/api.js'
import { openWorkspace } from '../drivers/workspace.js'
import { createStream, startStream, sentAcks } from '../drivers/simulator.js'
import { loadFixtureSource } from '../drivers/sourceLibrary.js'
import { boundPort, messagesShown, startReceiver } from '../drivers/receiver.js'
import { expectIdentitySurvives } from './pair.js'

/**
 * The Simulator/Receiver pair: the product's own two directions of one capability, over a real socket.
 *
 * Each side gets its own workspace, which is the app's own isolation boundary — streams and receivers are
 * partitioned by `WorkspaceId` — so neither side can see the other's resources by accident.
 */
test('a message set sent by the Simulator arrives intact at the Receiver', async ({ app }) => {
  const receiverPane = await openWorkspace(app.window, 'Receiver')
  await startReceiver(receiverPane)
  const port = await boundPort(receiverPane)

  const simulatorPane = await openWorkspace(app.window, 'Simulator')
  await loadFixtureSource(simulatorPane)
  await createStream(simulatorPane, { name: 'smoke', role: 'Client', host: '127.0.0.1', port })

  const api = await backend(app.window)
  const receiverWorkspaceId = await workspaceIdOf(api, 'Receiver')

  await expectIdentitySurvives({
    name: 'Simulator → Receiver',
    produce: async () => {
      await startStream(simulatorPane, 'smoke')
      return CONTROL_IDS
    },
    observed: async () => {
      const [receiver] = await receivers(api, receiverWorkspaceId)
      if (!receiver) {
        return []
      }
      return capturedControlIds(api, receiver.receiverId, receiver.messagesReceived)
    },
  })

  // The other half of the exchange. Identity above proves the messages *arrived*; this proves the app
  // read the acknowledgement back — a client that discarded ACKs entirely passed every flow here
  // until this was added, because `NoAck` is a normal outcome the product never complains about.
  // Whole-list equality, not "contains AA": one message acknowledged and one not is the case worth
  // catching, and a containment check would wave it through.
  await expect.poll(() => sentAcks(simulatorPane)).toEqual(CONTROL_IDS.map(() => 'AA'))

  // The oracle above reads the backend, because the feed has no MSH-10 column yet. This second assertion is what
  // proves the *UI* is wired to the same truth — a receiver that captured the messages but never said so on
  // screen is still a bug, and one only a UI-boundary suite can catch.
  await receiverPane.activate()
  await expect.poll(() => messagesShown(receiverPane)).toBe(CONTROL_IDS.length)
})
