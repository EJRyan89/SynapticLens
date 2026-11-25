import net from 'node:net'
import { ackFor, acknowledgedIdOf, controlIdOf, type AckWriter } from './hl7Text.js'
import { createFrameReader, frame } from './mllpFraming.js'

/** Read messages off a socket, recording their ids and acknowledging each with `writeAck`. */
function receiveInto(socket: net.Socket, ids: string[], writeAck: AckWriter = ackFor): void {
  const read = createFrameReader()

  socket.on('data', (chunk: Buffer | string) => {
    for (const raw of read(chunk)) {
      const id = controlIdOf(raw)
      ids.push(id)
      socket.write(frame(writeAck(raw)))
    }
  })

  // A reset while the app shuts down is normal, not a peer failure.
  socket.on('error', () => {})
}

export interface MllpPeer {
  /** The port it is listening on — assigned by the OS, so nothing here hardcodes one. */
  readonly port: number
  /** MSH-10 control ids seen so far, in arrival order. */
  received(): readonly string[]
  close(): Promise<void>
}

/**
 * A listener that speaks MLLP and knows nothing else about SynapticLens.
 *
 * This is the independent oracle. A Simulator↔Receiver loop is how the product is really used, but both ends
 * share `MllpCodec`, so a symmetric defect — both framing identically wrongly — would sail through it. Verified
 * rather than assumed: changing the codec's start block passed the loop and failed this.
 *
 * Framing is hand-rolled rather than taken from a library because it *is* three bytes; an HL7 *parser* would not
 * be, which is why ids are extracted by substring instead.
 */
export async function startMllpPeer(writeAck: AckWriter = ackFor): Promise<MllpPeer> {
  const ids: string[] = []
  const open = new Set<net.Socket>()

  const server = net.createServer((socket) => {
    // Tracked so teardown can destroy them. `net.Server.close()` only stops *new* connections and then waits for
    // the open ones, and the app holds its channel for the life of the stream — so an untracked close never
    // returns, hanging teardown until the test times out and reporting that instead of the real failure.
    // (`closeAllConnections` would do this for us, but that is `http.Server`, not `net.Server`.)
    open.add(socket)
    socket.on('close', () => open.delete(socket))
    receiveInto(socket, ids, writeAck)
  })

  await new Promise<void>((resolve) => server.listen(0, '127.0.0.1', resolve))
  const address = server.address()
  if (address === null || typeof address === 'string') {
    throw new Error('MLLP peer did not bind a TCP port')
  }

  return {
    port: address.port,
    received: () => [...ids],
    close: () =>
      new Promise<void>((resolve) => {
        for (const socket of open) {
          socket.destroy()
        }
        server.close(() => resolve())
      }),
  }
}

const connect = (port: number): Promise<net.Socket> =>
  new Promise((resolve, reject) => {
    const socket = net.createConnection({ port, host: '127.0.0.1' }, () => resolve(socket))
    socket.once('error', reject)
  })

export interface DialledPeer {
  /** MSH-10 control ids received from the far end, in arrival order. */
  received(): readonly string[]
  close(): Promise<void>
}

/**
 * Dial a **listening app** and consume what it pushes.
 *
 * The mirror of `startMllpPeer` for a Server-role stream, where the app binds and waits and the peer is the one
 * that connects. Ordering matters: the caller must confirm the app is actually listening — its bound port only
 * appears in the UI once the socket is up — before dialling, or the connection races the bind.
 */
export async function dialAndReceive(port: number): Promise<DialledPeer> {
  const ids: string[] = []
  const socket = await connect(port)
  receiveInto(socket, ids)

  return {
    received: () => [...ids],
    close: () =>
      new Promise<void>((resolve) => {
        socket.destroy()
        resolve()
      }),
  }
}

/**
 * Dial a **listening app** and send it messages, returning the control ids it acknowledged.
 *
 * This is the peer as *producer* — the direction the suite could not test before. The Receiver's inbound path
 * was otherwise only ever fed by the app's own Simulator, which shares its codec, so the same symmetric defect
 * that the consuming peer catches on egress had no counterpart on ingress.
 *
 * Returns the ids the ACKs *acknowledged* (MSA-2) rather than a bare count: an ACK naming the wrong message is
 * a real defect, and a count would miss it.
 */
export async function dialAndSend(port: number, messages: readonly string[]): Promise<string[]> {
  const socket = await connect(port)
  const read = createFrameReader()
  const acked: string[] = []

  try {
    const allAcked = new Promise<void>((resolve) => {
      socket.on('data', (chunk: Buffer | string) => {
        for (const raw of read(chunk)) {
          acked.push(acknowledgedIdOf(raw))
        }
        if (acked.length >= messages.length) {
          resolve()
        }
      })
    })

    for (const message of messages) {
      socket.write(frame(message))
    }

    // No timeout of its own: Playwright's test timeout is the bound. A second, shorter one here would just be a
    // different number to tune, and would report as a peer failure rather than as the flow's assertion.
    await allAcked
  } finally {
    socket.destroy()
  }

  return acked
}
