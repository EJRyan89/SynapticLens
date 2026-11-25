import tls from 'node:tls'
import { ackFor, controlIdOf } from './hl7Text.js'
import { createFrameReader, frame } from './mllpFraming.js'

/**
 * A peer that dials the app over TLS and consumes what it pushes.
 *
 * The counterpart to `mllpPeer`'s `dialAndReceive`, for an app listening with encryption on. It reuses that
 * peer's framing rather than restating it — TLS changes the socket, not the protocol — and the independence
 * that makes a peer worth having is unaffected: this still implements MLLP by hand and knows nothing about the
 * app beyond the wire.
 *
 * **It pins the app's certificate.** Passing the exported public certificate as `ca` is what makes this a test
 * of the certificate *store* rather than merely of encryption: the handshake only succeeds if the app presented
 * the certificate it was told to present, resolved by thumbprint through the real `CurrentUser\My`. With
 * `rejectUnauthorized: false` instead, an app that ignored `ServerCertificateId` entirely and presented
 * anything at all would pass — which is precisely the defect this exists to catch.
 */
export interface TlsPeerOptions {
  /** The app's certificate, public half — pinned, so the wrong certificate fails the handshake. */
  readonly ca: string
  /** A client certificate to present, for mTLS. Omit to present none. */
  readonly cert?: string
  readonly key?: string
}

export interface TlsPeer {
  /** MSH-10 control ids received from the app, in arrival order. */
  received(): readonly string[]
  close(): Promise<void>
}

const connect = (port: number, options: TlsPeerOptions): Promise<tls.TLSSocket> =>
  new Promise((resolve, reject) => {
    const socket = tls.connect(
      {
        port,
        host: 'localhost',
        ca: [options.ca],
        ...(options.cert && options.key ? { cert: options.cert, key: options.key } : {}),
        // The certificate is self-signed and pinned above, so the chain is exactly one entry and identity is
        // established by the pin. `localhost` matches its subject alternative name; this only stops node
        // additionally insisting on a CA-issued chain for a certificate it has been handed directly.
        checkServerIdentity: () => undefined,
      },
      () => resolve(socket),
    )
    socket.once('error', reject)
  })

/**
 * Dial a listening app over TLS and record the control ids it pushes.
 *
 * Ordering matters exactly as it does for the plain peer: the caller must confirm the app is listening — its
 * bound port only appears in the UI once the socket is up — before dialling, or the connection races the bind.
 */
export async function dialAndReceiveOverTls(
  port: number,
  options: TlsPeerOptions,
): Promise<TlsPeer> {
  const ids: string[] = []
  const socket = await connect(port, options)
  const read = createFrameReader()

  socket.on('data', (chunk: Buffer | string) => {
    for (const raw of read(chunk)) {
      const id = controlIdOf(raw)
      ids.push(id)
      socket.write(frame(ackFor(raw)))
    }
  })

  // A reset while the app shuts down is normal, not a peer failure.
  socket.on('error', () => {})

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
 * Dial the app and report what it did with the connection.
 *
 * The negative half of mTLS, and what keeps the positive honest: without it, an app ignoring
 * `RequireClientCert` would accept a peer presenting nothing and both tests would look identical.
 *
 * **`tls.connect` resolving is not acceptance.** Under TLS 1.3 the client certificate is sent after the
 * server's Finished, so the client considers the handshake complete before the server has judged it — a
 * refused peer *connects* and is then dropped. The verdict is therefore what a peer actually receives:
 * messages, or a closed socket and nothing. The wait is bounded because "nothing arrived" can only be judged
 * against a window, and an accepted peer receives immediately.
 */
export interface TlsDialOutcome {
  /** Control ids received before the connection ended. Empty when the app refused. */
  readonly received: readonly string[]
  /** Whether the connection failed or was dropped rather than staying up. */
  readonly ended: boolean
}

export async function dialAndObserve(
  port: number,
  options: TlsPeerOptions,
  windowMs = 3000,
): Promise<TlsDialOutcome> {
  const ids: string[] = []
  let ended = false
  let socket: tls.TLSSocket

  try {
    socket = await connect(port, options)
  } catch {
    // Refused during the handshake itself — the TLS 1.2 shape, and still possible under 1.3.
    return { received: [], ended: true }
  }

  const read = createFrameReader()
  socket.on('data', (chunk: Buffer | string) => {
    for (const raw of read(chunk)) {
      ids.push(controlIdOf(raw))
    }
  })
  socket.on('error', () => {
    ended = true
  })
  socket.on('close', () => {
    ended = true
  })

  await new Promise((resolve) => setTimeout(resolve, windowMs))
  socket.destroy()

  return { received: [...ids], ended }
}
