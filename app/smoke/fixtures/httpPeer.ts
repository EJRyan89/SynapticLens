import http from 'node:http'
import { ackFor, acknowledgedIdOf, controlIdOf } from './hl7Text.js'

/**
 * An HTTP peer that carries HL7 the way `HttpCodec` does.
 *
 * **The ACK is the response *body*, not the status code.** That is the whole contract, and it is the single
 * thing a reimplementation is most likely to get wrong — answering `200 OK` with an empty body looks like
 * success to anything checking `res.ok`, while carrying no acknowledgement at all. Every assertion here reads
 * the body; the status is only checked for being a success at all.
 *
 * Framing is HTTP's own: `Content-Length` delimits the message, so there is no start or end block and no
 * reassembly loop. A third distinct implementation rather than a variation on the other two.
 */

export interface HttpPeer {
  /** The port it bound — OS-assigned. */
  readonly port: number
  /** MSH-10 control ids seen so far, in arrival order. */
  received(): readonly string[]
  close(): Promise<void>
}

const bodyOf = (req: http.IncomingMessage): Promise<string> =>
  new Promise((resolve, reject) => {
    let body = ''
    req.setEncoding('utf8')
    req.on('data', (chunk: string) => (body += chunk))
    req.on('end', () => resolve(body))
    req.on('error', reject)
  })

/** Listen and consume: the app POSTs a message, this answers with the ACK in the body. */
export async function startHttpPeer(): Promise<HttpPeer> {
  const ids: string[] = []

  const server = http.createServer((req, res) => {
    void bodyOf(req).then((raw) => {
      const id = controlIdOf(raw)
      ids.push(id)
      // Deliberately a 200 *with* an ACK body. Returning 204, or 200 with nothing, is the mistake this peer
      // exists to be incapable of making silently.
      res.writeHead(200, { 'content-type': 'text/plain' })
      res.end(ackFor(raw))
    })
  })

  await new Promise<void>((resolve) => server.listen(0, '127.0.0.1', resolve))
  const address = server.address()
  if (address === null || typeof address === 'string') {
    throw new Error('HTTP peer did not bind a TCP port')
  }

  return {
    port: address.port,
    received: () => [...ids],
    close: () =>
      new Promise<void>((resolve) => {
        server.close(() => resolve())
      }),
  }
}

/**
 * POST messages to a listening app and collect the ids it acknowledged.
 *
 * Reads MSA-2 out of each **response body**. A peer that trusted the status code would pass against an app that
 * had stopped sending acknowledgements entirely.
 */
export async function postHttp(
  port: number,
  path: string,
  messages: readonly string[],
): Promise<string[]> {
  const acked: string[] = []

  for (const message of messages) {
    const res = await fetch(`http://127.0.0.1:${port}${path}`, {
      method: 'POST',
      headers: { 'content-type': 'text/plain' },
      body: message,
    })
    if (!res.ok) {
      throw new Error(`POST ${path} -> ${res.status} ${res.statusText}`)
    }
    acked.push(acknowledgedIdOf(await res.text()))
  }

  return acked
}
