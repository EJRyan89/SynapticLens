/**
 * The HL7 text handling every peer needs, independent of how the bytes travelled.
 *
 * Shared across the MLLP, UDP and HTTP peers because none of it is transport-specific — and because three copies
 * is precisely what the duplication gate exists to stop. What stays *per protocol* is framing: MLLP's start and
 * end blocks, a datagram's implicit boundary, an HTTP body. That genuinely differs, and each peer keeps its own.
 *
 * Nothing here reaches for the app's parser. The peers' whole value is being an independent implementation of
 * the contract, so a peer that shared `Hl7Parser` would be checking the app against itself.
 */

/**
 * MSH-10, the message's own control id.
 *
 * **A raw field split, not the parser's convention.** `Hl7Parser` inserts the field separator at index 1 so that
 * MSH-N lines up with index N; a plain `split('|')` does not, which puts MSH-10 at index 9. Do not "correct"
 * this to match `ParsedMessage`.
 */
export const controlIdOf = (raw: string): string => (raw.split('\r')[0] ?? '').split('|')[9] ?? ''

/**
 * MSA-2 — the id of the message an ACK is acknowledging.
 *
 * **Not MSH-10.** An acknowledgement carries its *own* fresh control id in MSH-10; the message it answers is
 * named in MSA-2. Reading MSH-10 here originally made a flow fail against a perfectly correct app: the ids came
 * back as opaque hex because they were the ACKs' identities rather than the requests'.
 */
export const acknowledgedIdOf = (raw: string): string =>
  (raw.split('\r').find((segment) => segment.startsWith('MSA')) ?? '').split('|')[2] ?? ''

/**
 * MSH-9.2 — the trigger event of the message being answered.
 *
 * Raw split like `controlIdOf`, so MSH-9 sits at index 8. Derived from the inbound message rather than written
 * as a constant: the peer's whole value is being an independent implementation, and one that assumed the
 * trigger would stop noticing if the app started sending a different one.
 *
 * Not exported, unlike its neighbours: only `ackMessageType` below needs it, and knip gates unused exports at
 * zero.
 */
const triggerOf = (raw: string): string =>
  ((raw.split('\r')[0] ?? '').split('|')[8] ?? '').split('^')[1] ?? ''

/**
 * How a peer answers one message. Takes the **whole inbound message**, not just its id: a conforming ACK needs
 * the trigger event as well, and an acknowledgement is a function of the message it answers.
 */
export type AckWriter = (raw: string) => string

/**
 * MSH-9 for an acknowledgement: `ACK^<trigger>^ACK`, matching what the app's own `AckBuilder` emits.
 *
 * All three components, because MSH-9.2 and MSH-9.3 are required from v2.5.1 onward and a bare `ACK` earns a
 * `Component-Required` finding on each. That is not theoretical — the peers sent a bare `ACK` until the
 * Simulator began validating the acknowledgements it reads back, at which point four flows started failing on
 * `AA (2!)` against peers that were themselves the non-conforming party.
 */
const ackMessageType = (raw: string): string => `ACK^${triggerOf(raw)}^ACK`

/**
 * An acknowledgement with no MSA segment — an MSH claiming to be an ACK, and then nothing.
 *
 * Not a hypothetical: it is a real interoperability failure, and the transport cannot tell the difference. The
 * bytes arrive, the frame is well formed, and the app is entitled to call the send acknowledged. Whether anyone
 * *notices* is the question the flow using this asks. Its MSH is otherwise conforming so that the missing MSA
 * is the *only* defect the flow can be reacting to.
 */
export const ackWithNoMsa: AckWriter = (raw) =>
  `MSH|^~\\&|SmokePeer|SmokePeer|SmokeSim|SmokeFac|20240101120000||${ackMessageType(raw)}|${controlIdOf(raw)}|P|2.5`

/** A minimal AA acknowledgement naming the answered id in MSA-2, as the app's own receivers do. */
export const ackFor: AckWriter = (raw) =>
  [
    `MSH|^~\\&|SmokePeer|SmokePeer|SmokeSim|SmokeFac|20240101120000||${ackMessageType(raw)}|${controlIdOf(raw)}|P|2.5`,
    `MSA|AA|${controlIdOf(raw)}`,
  ].join('\r')
