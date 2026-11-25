import { test, expect, type SmokeApp } from '../fixtures/app.js'
import { CONTROL_IDS } from '../fixtures/messages.js'
import { dialAndObserve, dialAndReceiveOverTls, type TlsPeer } from '../fixtures/tlsPeer.js'
import { openWorkspace } from '../drivers/workspace.js'
import { createStream, startStream, boundPort } from '../drivers/simulator.js'
import { loadFixtureSource } from '../drivers/sourceLibrary.js'
import { expectIdentitySurvives } from './pair.js'

/**
 * Mutual TLS: the app demands a client certificate, and means it.
 *
 * The two tests here are a pair and neither is worth much alone. The accepting one proves a peer that presents
 * a certificate gets through; the refusing one proves the demand is real. Without the refusal, an app that
 * ignored `RequireClientCert` entirely would pass the first and look identical — which is exactly the class of
 * defect that already happened once here, when the certificate store was wired to nothing and every TLS option
 * was accepted and discarded.
 */

/** Start an mTLS-demanding encrypted Simulator and return the port it bound. */
async function startMutualTlsStream(app: SmokeApp): Promise<number> {
  const pane = await openWorkspace(app.window, 'Simulator')
  await loadFixtureSource(pane)
  await createStream(pane, {
    name: 'smoke-mtls',
    role: 'Server',
    port: 0,
    tls: { certSubject: app.certificates.subject, requireClientCert: true },
  })

  await startStream(pane, 'smoke-mtls')
  return boundPort(pane, 'smoke-mtls')
}

test('a peer presenting a client certificate completes the mutual handshake', async ({ app }) => {
  let peer: TlsPeer | undefined
  try {
    const port = await startMutualTlsStream(app)

    const dialled = await dialAndReceiveOverTls(port, {
      ca: app.certificates.serverCertPem,
      cert: app.certificates.clientCertPem,
      key: app.certificates.clientKeyPem,
    })
    peer = dialled

    await expectIdentitySurvives({
      name: 'mutual-TLS Simulator → client-certificate peer',
      produce: () => Promise.resolve(CONTROL_IDS),
      observed: () => Promise.resolve(dialled.received()),
    })
  } finally {
    await peer?.close()
  }
})

test('a peer presenting no client certificate is refused', async ({ app }) => {
  const port = await startMutualTlsStream(app)

  // Same pin, same everything — only the client certificate is missing. Anything else differing would leave
  // the refusal explicable by something other than the thing under test.
  const outcome = await dialAndObserve(port, { ca: app.certificates.serverCertPem })

  // The assertion that matters: an uncertified peer gets no data. The accepting test above receives all of
  // CONTROL_IDS through the identical path, so this is a real contrast rather than a claim about timing.
  expect(outcome.received).toEqual([])
  expect(outcome.ended).toBe(true)
})
