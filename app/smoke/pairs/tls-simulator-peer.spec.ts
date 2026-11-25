import { test } from '../fixtures/app.js'
import { CONTROL_IDS } from '../fixtures/messages.js'
import { dialAndReceiveOverTls, type TlsPeer } from '../fixtures/tlsPeer.js'
import { openWorkspace } from '../drivers/workspace.js'
import { createStream, startStream, boundPort } from '../drivers/simulator.js'
import { loadFixtureSource } from '../drivers/sourceLibrary.js'
import { expectIdentitySurvives } from './pair.js'

/**
 * An encrypted Simulator, against a peer that pins the certificate it was told to expect.
 *
 * TLS was the last transport with no flow, and the riskiest one to leave uncovered: the certificate source was
 * once wired to nothing, so the selected certificate was accepted and silently ignored. The unit tests that cover
 * TLS today all *substitute* `ICertificateSource` — "no OS store is read" — so nothing anywhere exercised the
 * path the UI actually uses, end to end, against the packaged app. That makes this flow the only proof that
 * `WindowsCertificateStore` works, which is why it must keep passing unedited through changes to the source.
 *
 * **The pin is what makes this a test of the store rather than of encryption.** The peer passes the app's
 * exported certificate as its `ca`, so the handshake only completes if the app presented the certificate the
 * operator selected, resolved by thumbprint out of the real `CurrentUser\My`. Accepting anything would let an
 * app that ignored the selection entirely pass.
 */
test('an encrypted Simulator presents the selected certificate and reaches a pinning peer', async ({
  app,
}) => {
  let peer: TlsPeer | undefined
  try {
    const pane = await openWorkspace(app.window, 'Simulator')
    await loadFixtureSource(pane)
    await createStream(pane, {
      name: 'smoke-tls',
      role: 'Server',
      port: 0,
      tls: { certSubject: app.certificates.subject },
    })

    await startStream(pane, 'smoke-tls')
    // Also the synchronisation point: the port only appears once the socket is up, so dialling before this
    // would race the bind.
    const port = await boundPort(pane, 'smoke-tls')

    const dialled = await dialAndReceiveOverTls(port, { ca: app.certificates.serverCertPem })
    peer = dialled

    await expectIdentitySurvives({
      name: 'encrypted Simulator → pinning TLS peer',
      produce: () => Promise.resolve(CONTROL_IDS),
      observed: () => Promise.resolve(dialled.received()),
    })
  } finally {
    await peer?.close()
  }
})
