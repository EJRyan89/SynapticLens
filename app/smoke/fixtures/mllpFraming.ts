/**
 * MLLP framing, shared by every peer that speaks it over a stream.
 *
 * The suite's rule is one peer per transport, *because framing is what differs* — a UDP datagram and an HTTP
 * body are genuinely different problems, so sharing there would defeat the point. TLS is the case that rule does
 * not cover: it is MLLP, byte for byte, over an encrypted socket. Only the socket differs, so duplicating the
 * deframer for it would be copying the one part most worth getting right once — and the duplication gate would
 * say so.
 */

const VT = 0x0b
const FS = 0x1c
const CR = 0x0d

/** Wrap a payload in MLLP's start and end blocks. */
export const frame = (payload: string): Buffer =>
  Buffer.concat([Buffer.of(VT), Buffer.from(payload, 'utf8'), Buffer.of(FS, CR)])

/**
 * A stateful MLLP deframer: feed it socket chunks, get back whole messages.
 *
 * A frame can arrive split across reads or two can arrive in one, which is the case a naive read-per-message
 * peer gets wrong.
 */
export function createFrameReader(): (chunk: Buffer | string) => string[] {
  let buffer = Buffer.alloc(0)

  return (chunk) => {
    // Typed as a union because a socket *could* have an encoding set; these do not, so it is always a Buffer at
    // runtime. Handled rather than cast — a silent `as Buffer` would corrupt frame boundaries if that changed.
    buffer = Buffer.concat([buffer, typeof chunk === 'string' ? Buffer.from(chunk, 'utf8') : chunk])

    const payloads: string[] = []
    for (;;) {
      const start = buffer.indexOf(VT)
      const end = buffer.indexOf(FS, start + 1)
      if (start === -1 || end === -1 || buffer[end + 1] !== CR) {
        break
      }
      payloads.push(buffer.subarray(start + 1, end).toString('utf8'))
      buffer = buffer.subarray(end + 2)
    }
    return payloads
  }
}
