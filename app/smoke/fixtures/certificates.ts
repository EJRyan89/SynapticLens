import { execFile } from 'node:child_process'
import { randomBytes } from 'node:crypto'
import fs from 'node:fs/promises'
import path from 'node:path'
import { promisify } from 'node:util'
import selfsigned from 'selfsigned'
import { withCertificateLock } from './certificateLock.js'

/**
 * The certificates the TLS flows need, and their lifecycle.
 *
 * **On Windows this reaches outside the suite's isolation, because it has to.** `WindowsCertificateStore` —
 * the source chosen there — reads the *OS* store (`CurrentUser\My`) by thumbprint, so `LOCALAPPDATA` isolation
 * cannot reach it. Why that is accepted, and how the lock came about, is in `docs/reference/design.md` under
 * the smoke suite.
 *
 * **Everywhere else it does not, and the difference is worth reading before touching either path.** The app
 * reads a directory of PEM files, that directory sits inside the per-test config directory the app fixture
 * deletes, and so none of the machinery Windows needs applies: no store write, no `certificateLock`, no reaper
 * for leavings a killed process left behind, and nothing to remove afterwards. It is the shorter of the two
 * branches.
 *
 * The **peer's** client certificate is generated in-process and never enters the store: the server checks a
 * client certificate was *presented* (`!RequireClientCert || cert is not null`), not that it chains to anything,
 * so minting it there would double the residue for no coverage.
 */

/** Family prefix, so the reaper can tell this suite's leavings from a developer's real certificates. */
const SMOKE_CERT_FAMILY = 'SynapticLens-Smoke-Test'

export interface SmokeCertificates {
  /**
   * The subject this run's certificate carries — the family name plus a per-run suffix.
   *
   * Unique per run so no two runs sweep or select each other's, and so the driver's dropdown has one defined
   * answer when it picks *by subject*.
   *
   * **Uniqueness is not what makes concurrency safe** — a distinct name stops two runs confusing each other's
   * certificates, not two processes writing the store at once. `certificateLock.ts` covers that; do not remove
   * it on the strength of this field.
   */
  readonly subject: string
  /** The app's certificate, public half only — the peer pins this as its `ca`. */
  readonly serverCertPem: string
  /** A client certificate for the peer to present under mTLS. Never enters a store. */
  readonly clientCertPem: string
  readonly clientKeyPem: string

  /**
   * Put the app's certificate where *this platform's* source will look for it.
   *
   * Behaviour rather than data, so no caller needs a platform branch: on Windows it does nothing, because
   * creating the certificate already installed it in the store the app reads. Where the app reads a directory
   * of PEM files, this is what writes one.
   */
  install(certificatesDir: string): Promise<void>

  /**
   * Undo whatever reached outside the suite's isolation, and nothing that did not.
   *
   * On Windows that means removing this run's certificate from `CurrentUser\My` by thumbprint. Elsewhere it is
   * a no-op: the certificate is a file inside the per-test config directory, which the app fixture already
   * removes wholesale — so there is nothing left behind to clean up, and no thumbprint to track.
   */
  dispose(): Promise<void>
}

const execFileAsync = promisify(execFile)

/**
 * Run one PowerShell script and return its trimmed stdout.
 *
 * **Must stay asynchronous.** These run inside `withCertificateLock`, and `proper-lockfile` holds its claim by
 * touching the lock's mtime on a timer — a timer cannot fire while the event loop is blocked, so a synchronous
 * call here would age the lock out from under its own holder and admit a second worker. Anything added to the
 * critical section is held to the same rule.
 */
const powershell = async (script: string): Promise<string> => {
  const { stdout } = await execFileAsync(
    'pwsh',
    ['-NoProfile', '-NonInteractive', '-Command', script],
    { encoding: 'utf8' },
  )
  return stdout.trim()
}

/** DER bytes to PEM, at the 64-character line width the format expects. */
const toPem = (base64: string): string =>
  `-----BEGIN CERTIFICATE-----\n${base64.replace(/(.{64})/g, '$1\n').trimEnd()}\n-----END CERTIFICATE-----\n`

/**
 * Reap this suite's *expired* leavings, and only those. Runs before creating, because a Playwright timeout
 * kills the process and no `finally` at any scope survives that.
 *
 * **The expiry filter is what makes the selection correct**, not merely serialised: every certificate is minted
 * a day out, so an expired one provably belongs to no live run — a fact about the data rather than a guess
 * about elapsed time.
 *
 * **Assumes the lock is already held and must not take it** — `proper-lockfile` is not reentrant, so acquiring
 * it here deadlocks against the caller that owns it.
 */
async function reapExpiredSmokeCertificates(): Promise<void> {
  await powershell(
    `Get-ChildItem Cert:\\CurrentUser\\My ` +
      `| Where-Object { $_.Subject -like '*${SMOKE_CERT_FAMILY}*' -and $_.NotAfter -lt (Get-Date) } ` +
      `| ForEach-Object { Remove-Item -Path $_.PSPath -Force }`,
  )
}

/**
 * Remove one certificate by thumbprint — this run's, and nothing else's. By thumbprint rather than subject
 * because a subject match is the one thing that could reach into a concurrent run.
 *
 * **Under the lock, like the mint**: the contended resource is the store, not any one operation on it, so a
 * teardown racing another worker's `New-SelfSignedCertificate` is the same concurrent write.
 */
async function removeSmokeCertificate(thumbprint: string): Promise<void> {
  await withCertificateLock(async () => {
    await powershell(
      `Remove-Item -Path 'Cert:\\CurrentUser\\My\\${thumbprint}' -Force -ErrorAction SilentlyContinue`,
    )
  })
}

/** One day out, so anything that escapes cleanup expires on its own rather than lingering. */
const tomorrow = (): Date => new Date(Date.now() + 24 * 60 * 60 * 1000)

/**
 * Mint a certificate in process, with `localhost` as a subject alternative name.
 *
 * The SAN is not optional: without it node rejects the certificate during the handshake, before any of the
 * app's behaviour is reached — which is the same reason the Windows path passes `-DnsName localhost`.
 */
const mintPem = async (commonName: string): Promise<{ cert: string; private: string }> =>
  await selfsigned.generate([{ name: 'commonName', value: commonName }], {
    notAfterDate: tomorrow(),
    extensions: [{ name: 'subjectAltName', altNames: [{ type: 2, value: 'localhost' }] }],
  })

/**
 * Install the app's certificate where this platform's certificate source will find it, and mint the peer's.
 *
 * **The two platforms are not symmetrical, and the asymmetry is the point.** Windows reads the OS store, so
 * this reaches outside the suite's isolation and has to clean up after itself — hence the lock, the reaper and
 * the removal by thumbprint. Everywhere else the app reads a directory of PEM files, and that directory lives
 * inside the per-test config directory the app fixture already deletes: no store, no lock, no reaper, nothing
 * to dispose.
 */
export async function createSmokeCertificates(): Promise<SmokeCertificates> {
  // Pid for traceability back to the run that leaked it, randomness because a pid can repeat.
  const subject = `${SMOKE_CERT_FAMILY}-${process.pid}-${randomBytes(4).toString('hex')}`

  // Short-lived to match the app's certificate: nothing this suite mints should outlive the day it ran.
  const peer = await mintPem('SynapticLens-Smoke-Peer')
  const peerHalves = { clientCertPem: peer.cert, clientKeyPem: peer.private }

  if (process.platform !== 'win32') {
    const server = await mintPem(subject)
    return {
      subject,
      serverCertPem: server.cert,
      ...peerHalves,
      // Cert and key in one document, which is the shape FileCertificateSource reads. Named for the subject so
      // a stray file traces back to the run that wrote it, though nothing should escape the temp directory.
      install: async (certificatesDir) => {
        await fs.mkdir(certificatesDir, { recursive: true })
        await fs.writeFile(
          path.join(certificatesDir, `${subject}.pem`),
          `${server.cert}\n${server.private}`,
          'utf8',
        )
      },
      dispose: async () => {
        /* The file lives in the config directory the app fixture removes; nothing reached outside it. */
      },
    }
  }

  // Everything touching the store happens here and nothing that does not — the peer's certificate above is
  // minted outside, because holding a machine-wide mutex across uncontended work serialises the suite for free.
  const { thumbprint, serverCertPem } = await withCertificateLock(async () => {
    await reapExpiredSmokeCertificates()

    // `-DnsName localhost` is the subject alternative name: without a SAN, node rejects the certificate before
    // any of the app's behaviour is reached.
    const created = await powershell(
      `(New-SelfSignedCertificate ` +
        `-Subject 'CN=${subject}' ` +
        `-DnsName 'localhost' ` +
        `-CertStoreLocation 'Cert:\\CurrentUser\\My' ` +
        `-NotAfter (Get-Date).AddDays(1)).Thumbprint`,
    )

    const exported = await powershell(
      `[Convert]::ToBase64String((Get-Item Cert:\\CurrentUser\\My\\${created}).RawData)`,
    )

    return { thumbprint: created, serverCertPem: toPem(exported) }
  })

  return {
    subject,
    serverCertPem,
    ...peerHalves,
    install: async () => {
      /* Creating it installed it: the store the app reads is where New-SelfSignedCertificate already put it. */
    },
    dispose: () => removeSmokeCertificate(thumbprint),
  }
}
