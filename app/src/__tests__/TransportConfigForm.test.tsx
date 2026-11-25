import { render, screen, fireEvent, waitFor } from '@testing-library/react'
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'
import TransportConfigForm from '../shared/TransportConfigForm.jsx'
import { defaultTransport, type TransportOptions } from '../shared/transportDefaults.js'
import { REJECTED_LOADS } from '../test/rejectedLoads.js'

// The encrypted branch fetches certificates on mount; return one fixture cert so the test can both
// assert the dropdowns populate and `await` the async state update (avoiding an act() warning).
vi.mock('../api/http.js', () => ({
  Api: { certificates: vi.fn() },
}))

import { Api } from '../api/http.js'

type CertificateSource = Awaited<ReturnType<typeof Api.certificates>>

// `id` and `thumbprint` are deliberately *different* strings. They are equal in reality only for the OS store,
// and a fixture that made them equal could not tell the two selects apart — which is the whole point of the
// split: Server role sends the source's id, Client role sends the peer's thumbprint.
const storeWithOneCert: CertificateSource = {
  kind: 'Store',
  location: null,
  certificates: [
    {
      id: 'server.pem',
      thumbprint: 'AB12',
      subject: 'CN=Test',
      issuer: 'CN=Test',
      notAfter: '2030-01-01T00:00:00Z',
      hasPrivateKey: true,
    },
  ],
}

beforeEach(() => {
  // Re-established per test rather than set once at the factory: one case below rejects, and a
  // `mockRejectedValueOnce` left in the queue would surface as an unrelated test's empty picker.
  vi.mocked(Api.certificates).mockResolvedValue(storeWithOneCert)
})

afterEach(() => {
  vi.restoreAllMocks() // the `console.error` spies; the `Api` mocks are `vi.fn`s, which this leaves alone
})

describe('TransportConfigForm (parity guard)', () => {
  it('shows TCP role + framing and emits the TransportOptions shape', () => {
    let value = { ...defaultTransport }
    const onChange = vi.fn((v) => {
      value = v
    })
    render(<TransportConfigForm value={value} onChange={onChange} />)

    expect(screen.getByTestId('protocol')).toBeInTheDocument()
    expect(screen.getByTestId('role')).toBeInTheDocument()
    expect(screen.getByTestId('framing')).toBeInTheDocument()

    fireEvent.change(screen.getByTestId('port'), { target: { value: '9999' } })
    expect(onChange).toHaveBeenCalled()
    expect(onChange.mock.calls.at(-1)![0]).toMatchObject({
      protocol: 'Tcp',
      role: 'Client',
      port: 9999,
    })
  })

  it('switching to HTTP reveals the path field and hides framing', () => {
    const value: TransportOptions = { ...defaultTransport, protocol: 'Http' }
    render(<TransportConfigForm value={value} onChange={() => {}} />)
    expect(screen.getByTestId('httpPath')).toBeInTheDocument()
    expect(screen.queryByTestId('framing')).not.toBeInTheDocument()
  })

  it('every Client transport (incl. HTTP) lets you enter a host name or IP', () => {
    for (const protocol of ['Tcp', 'Udp', 'Http'] as const) {
      const onChange = vi.fn()
      const { unmount } = render(
        <TransportConfigForm
          value={{ ...defaultTransport, protocol, role: 'Client' }}
          onChange={onChange}
        />,
      )
      const host = screen.getByTestId('host') // present for HTTP too, not just TCP/UDP
      fireEvent.change(host, { target: { value: 'hl7.example.org' } })
      expect(onChange.mock.calls.at(-1)![0]).toMatchObject({ host: 'hl7.example.org' })
      unmount()
    }
  })

  it('encrypted reveals cert + mTLS fields and lists fetched certificates', async () => {
    const value = { ...defaultTransport, encrypted: true }
    render(<TransportConfigForm value={value} onChange={() => {}} />)
    expect(screen.getByTestId('serverCert')).toBeInTheDocument()
    expect(screen.getByTestId('clientCert')).toBeInTheDocument()
    // Awaiting the async certificates() fetch (which populates both dropdowns) flushes the state
    // update inside act(), so it no longer warns.
    expect(await screen.findAllByRole('option', { name: /CN=Test/ })).toHaveLength(2)
  })
})

// "Require client cert" alone admits any certificate a client presents; the pin is what says whose. Both
// directions render this form, so the Simulator's and the Receiver's listeners get the same control.
describe('TransportConfigForm — pinning the client certificate a listener accepts', () => {
  const listener: TransportOptions = {
    ...defaultTransport,
    role: 'Server',
    encrypted: true,
    requireClientCert: true,
  }

  it('offers the pin only once a client certificate is required', async () => {
    const { rerender } = render(
      <TransportConfigForm value={{ ...listener, requireClientCert: false }} onChange={() => {}} />,
    )
    await waitFor(() => expect(Api.certificates).toHaveBeenCalled())
    expect(screen.queryByTestId('expectedClientCert')).not.toBeInTheDocument()

    rerender(<TransportConfigForm value={listener} onChange={() => {}} />)
    expect(screen.getByTestId('expectedClientCert')).toBeInTheDocument()
  })

  it('says plainly that no pin means any certificate', async () => {
    render(<TransportConfigForm value={listener} onChange={() => {}} />)

    expect(
      await screen.findByRole('option', { name: 'Any certificate the client presents' }),
    ).toBeInTheDocument()
  })

  it('pins the certificate’s identity — its thumbprint, never the source’s file name', async () => {
    const onChange = vi.fn()
    render(<TransportConfigForm value={listener} onChange={onChange} />)
    await screen.findAllByRole('option', { name: /CN=Test/ })

    fireEvent.change(screen.getByTestId('expectedClientCert'), { target: { value: 'AB12' } })
    expect(onChange.mock.calls.at(-1)![0]).toMatchObject({ expectedClientThumbprint: 'AB12' })

    fireEvent.change(screen.getByTestId('expectedClientCert'), { target: { value: '' } })
    expect(onChange.mock.calls.at(-1)![0]).toMatchObject({ expectedClientThumbprint: null })
  })
})

describe('TransportConfigForm — a certificate store that cannot be read', () => {
  const encrypted: TransportOptions = { ...defaultTransport, encrypted: true }

  /**
   * An empty picker and an unreadable store are different facts, and only one of them is the user's problem.
   *
   * A catch of `setCerts([])` renders a list containing only "None" — exactly what a machine with no
   * certificates installed shows. An operator whose certificate *is* installed would go looking for it
   * in certmgr rather than at the thing that actually failed. The silent-degradation rule in
   * `docs/guidelines/code-review.md`: when a path stands down, it has to say so.
   */
  it('says the store could not be read instead of showing an empty picker', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {})
    vi.mocked(Api.certificates).mockRejectedValueOnce(REJECTED_LOADS.answeredWithoutReason.cause)

    render(<TransportConfigForm value={encrypted} onChange={vi.fn()} />)

    expect(
      await screen.findByText(
        'Could not read the certificate store — this list may be incomplete.',
      ),
    ).toBeInTheDocument()
  })

  /**
   * A backend that is not there and a store the backend could not open are fixed in different places, so the
   * line names which — and the console hears the whole error, which the sentence condenses.
   */
  it.each([
    ['the backend is not answering', REJECTED_LOADS.unreachable],
    ['the backend said why', REJECTED_LOADS.answeredWithReason],
  ])('names the failure when the store cannot be read because %s', async (_, load) => {
    const reported = vi.spyOn(console, 'error').mockImplementation(() => {})
    vi.mocked(Api.certificates).mockRejectedValueOnce(load.cause)

    render(<TransportConfigForm value={encrypted} onChange={vi.fn()} />)

    expect(await screen.findByText(load.says)).toBeInTheDocument()
    expect(reported).toHaveBeenCalledWith(
      '[SynapticLens] reading the certificate store failed:',
      load.cause,
    )
  })

  it('says nothing of the sort when the store simply holds no certificates', async () => {
    vi.mocked(Api.certificates).mockResolvedValue({
      kind: 'Store',
      location: null,
      certificates: [],
    })

    render(<TransportConfigForm value={encrypted} onChange={vi.fn()} />)

    await waitFor(() => expect(Api.certificates).toHaveBeenCalled())
    expect(screen.queryByText(/Could not read the certificate store/)).not.toBeInTheDocument()
  })

  /**
   * The third state. An empty list from a directory-reading platform is not "nothing is installed" — it is
   * "nothing is in *that folder* yet", and the folder is the actionable part. Without this the two are the same
   * screen, which is the trap the two cases above already exist to avoid one level up.
   */
  it('names the directory when certificates come from files, so an empty picker says where to put one', async () => {
    vi.mocked(Api.certificates).mockResolvedValue({
      kind: 'Files',
      location: '/home/ed/.local/share/SynapticLens/certificates',
      certificates: [],
    })

    render(<TransportConfigForm value={encrypted} onChange={vi.fn()} />)

    expect(
      await screen.findByText(/\/home\/ed\/\.local\/share\/SynapticLens\/certificates/),
    ).toBeInTheDocument()
    expect(screen.queryByText(/Could not read the certificate store/)).not.toBeInTheDocument()
  })

  it('names no directory for the OS store, which has no path worth showing', async () => {
    render(<TransportConfigForm value={encrypted} onChange={vi.fn()} />)

    await waitFor(() => expect(Api.certificates).toHaveBeenCalled())
    expect(screen.queryByText(/Certificates are read from/)).not.toBeInTheDocument()
  })
})

// UDP has no encryption — the backend refuses a UDP endpoint marked encrypted — so the form must neither offer
// the flag nor let one set elsewhere through. Both directions render this form, so this covers both.
describe('TransportConfigForm — UDP is never encrypted', () => {
  const udp: TransportOptions = { ...defaultTransport, protocol: 'Udp' }

  it('offers no encryption or certificate controls for UDP, and fetches no certificates', () => {
    render(<TransportConfigForm value={{ ...udp, encrypted: true }} onChange={() => {}} />)

    expect(screen.queryByTestId('encrypted')).not.toBeInTheDocument()
    expect(screen.queryByTestId('serverCert')).not.toBeInTheDocument()
    expect(screen.queryByTestId('clientCert')).not.toBeInTheDocument()
    expect(Api.certificates).not.toHaveBeenCalled()
  })

  it('still offers encryption for TCP and HTTP', () => {
    for (const protocol of ['Tcp', 'Http'] as const) {
      const { unmount } = render(
        <TransportConfigForm value={{ ...defaultTransport, protocol }} onChange={() => {}} />,
      )
      expect(screen.getByTestId('encrypted')).toBeInTheDocument()
      unmount()
    }
  })

  it('switching an encrypted TCP connection to UDP turns encryption off', async () => {
    const onChange = vi.fn()
    render(
      <TransportConfigForm value={{ ...defaultTransport, encrypted: true }} onChange={onChange} />,
    )
    await waitFor(() => expect(Api.certificates).toHaveBeenCalled())

    fireEvent.change(screen.getByTestId('protocol'), { target: { value: 'Udp' } })
    expect(onChange.mock.calls.at(-1)![0]).toMatchObject({ protocol: 'Udp', encrypted: false })
  })

  it('clears a stale encrypted flag on UDP at the first edit, since no control is left to clear it', () => {
    const onChange = vi.fn()
    render(<TransportConfigForm value={{ ...udp, encrypted: true }} onChange={onChange} />)

    fireEvent.change(screen.getByTestId('port'), { target: { value: '2575' } })
    expect(onChange.mock.calls.at(-1)![0]).toMatchObject({ port: 2575, encrypted: false })
  })
})
