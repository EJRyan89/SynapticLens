import { test, expect } from '../fixtures/app.js'
import { CONTROL_IDS } from '../fixtures/messages.js'
import { ackWithNoMsa } from '../fixtures/hl7Text.js'
import { startMllpPeer, type MllpPeer } from '../fixtures/mllpPeer.js'
import { openWorkspace } from '../drivers/workspace.js'
import {
  ackFindingRules,
  createStream,
  openFirstSentRow,
  sentAcks,
  startStream,
} from '../drivers/simulator.js'
import { loadFixtureSource } from '../drivers/sourceLibrary.js'

/**
 * The Simulator against a peer that answers badly, and whether the operator is told.
 *
 * Every other flow in this suite pairs a producer with a consumer that behaves. This one keeps the same
 * partnership and breaks only the *response*: the peer accepts each message and answers with an MSH that says
 * ACK and carries no MSA. Nothing about the transport is wrong — the frame is well formed, the bytes arrive, the
 * send completes — so the whole exchange is one the product could report as healthy and, until acknowledgement
 * checking landed, did.
 *
 * The end-to-end payoff of the last three changes. The peers' ability to answer wrongly was proven by planting
 * against them four times; this is the first flow where answering wrongly is the *subject* rather than the
 * sabotage.
 */
test('the Simulator reports an acknowledgement that arrives without an MSA', async ({ app }) => {
  let peer: MllpPeer | undefined
  try {
    peer = await startMllpPeer(ackWithNoMsa)

    const pane = await openWorkspace(app.window, 'Simulator')
    await loadFixtureSource(pane)
    await createStream(pane, {
      name: 'smoke-bad-ack',
      role: 'Client',
      host: '127.0.0.1',
      port: peer.port,
    })

    const listening = peer
    await startStream(pane, 'smoke-bad-ack')

    // The messages still arrive: this is not a delivery failure, which is exactly what makes it worth a flow.
    await expect.poll(() => listening.received()).toEqual([...CONTROL_IDS])

    // Every row is marked, not just the first — an implementation that checked once and cached would pass a
    // weaker assertion. The shape `<code> (<n>!)` comes from the feed's own marker; the codes differ from AA
    // here because an ACK with no MSA has no MSA-1 to read an outcome from, so the code itself is not asserted.
    await expect
      .poll(() => sentAcks(pane))
      .toEqual(CONTROL_IDS.map(() => expect.stringMatching(/\(\d+!\)$/)))

    // And the detail pane says *what* is wrong, by published rule id rather than by prose.
    await openFirstSentRow(pane)
    await expect.poll(() => ackFindingRules(pane)).toContain('Required-Segment')
  } finally {
    await peer?.close()
  }
})
