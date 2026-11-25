import dgram from 'node:dgram'
import { ackFor, acknowledgedIdOf, controlIdOf } from './hl7Text.js'

/**
 * A UDP peer that speaks HL7 datagrams and nothing else.
 *
 * **There is no framing here, and that is the point.** A datagram carries its own length, so one datagram is one
 * message — no start block, no end block, no reassembly. That makes this peer a genuinely different
 * implementation from the MLLP one rather than a copy with the delimiters changed, which is why the transports
 * were worth smoking separately.
 *
 * The interesting part is **addressing**. UDP has no connection to reply down, so an acknowledgement goes back
 * to the address the datagram arrived from (`rinfo`). Get that wrong and the ACK is sent into the void while the
 * message itself still arrives — which would look like a working transport in a test that only counted arrivals.
 */

export interface UdpPeer {
  /** The port it bound — assigned by the OS, so nothing hardcodes one. */
  readonly port: number
  /** MSH-10 control ids seen so far, in arrival order. */
  received(): readonly string[]
  close(): Promise<void>
}

/** Bind and consume: the app sends, this acknowledges each datagram back to its sender. */
export async function startUdpPeer(): Promise<UdpPeer> {
  const ids: string[] = []
  const socket = dgram.createSocket('udp4')

  socket.on('message', (payload, rinfo) => {
    const raw = payload.toString('utf8')
    ids.push(controlIdOf(raw))
    // Back to rinfo, not to a remembered address: successive datagrams can legitimately come from different
    // senders, and a peer that replied to the first one forever would still pass an arrivals-only assertion.
    socket.send(Buffer.from(ackFor(raw), 'utf8'), rinfo.port, rinfo.address)
  })

  await new Promise<void>((resolve) => socket.bind(0, '127.0.0.1', resolve))

  return {
    port: socket.address().port,
    received: () => [...ids],
    close: () =>
      new Promise<void>((resolve) => {
        socket.close(() => resolve())
      }),
  }
}

/**
 * Send datagrams to a listening app and collect the ids it acknowledged.
 *
 * Returns MSA-2 values rather than a count: an ACK naming the wrong message is a real defect that a count would
 * miss. No per-send timeout of its own — Playwright's test timeout is the bound, and a second number here would
 * just be another thing to tune.
 */
export async function sendUdp(port: number, messages: readonly string[]): Promise<string[]> {
  const socket = dgram.createSocket('udp4')
  const acked: string[] = []

  try {
    const allAcked = new Promise<void>((resolve) => {
      socket.on('message', (payload) => {
        acked.push(acknowledgedIdOf(payload.toString('utf8')))
        if (acked.length >= messages.length) {
          resolve()
        }
      })
    })

    // Bound before sending so the reply has somewhere to land: an unbound socket gets an ephemeral port on first
    // send, which works, but binding explicitly makes the receive path exist before anything can answer it.
    await new Promise<void>((resolve) => socket.bind(0, '127.0.0.1', resolve))

    for (const message of messages) {
      socket.send(Buffer.from(message, 'utf8'), port, '127.0.0.1')
    }

    await allAcked
  } finally {
    await new Promise<void>((resolve) => socket.close(() => resolve()))
  }

  return acked
}
