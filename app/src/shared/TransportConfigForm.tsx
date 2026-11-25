import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Api } from '../api/http.js'
import { useFailureText } from './failureText.js'
import { reportError } from './reportError.js'
import { Field, Checkbox, Input, NumberInput, Select } from './ui/index.js'
import { transportLabel } from './transportLabels.js'
import type { TransportOptions, Protocol, Framing, TransportRole } from './transportDefaults.js'

type CertificateSource = Awaited<ReturnType<typeof Api.certificates>>
type Cert = CertificateSource['certificates'][number]

/**
 * Single source of truth for transport configuration, reused by the Simulator's ConnectionPanel and
 * the Receiver's ReceiverPanel so the two never drift. Emits a `TransportOptions` object via onChange.
 */
export default function TransportConfigForm({
  value,
  onChange,
}: {
  value: TransportOptions
  onChange: (next: TransportOptions) => void
}) {
  const { t } = useTranslation('transport')
  const failureText = useFailureText()
  const [source, setSource] = useState<CertificateSource | null>(null)
  // An unreadable store is not an empty one. `setCerts([])` on failure rendered a picker holding only "None",
  // which is exactly what a machine with no certificates installed shows — so an operator whose certificate is
  // installed would go hunting in certmgr instead of at the thing that actually broke. Tracked separately so the
  // two states can look different.
  const [certsUnavailable, setCertsUnavailable] = useState(false)
  // And why it could not be read, because a backend that is not there and a store the backend could not open
  // are fixed in different places.
  const [certsCause, setCertsCause] = useState<unknown>(null)
  const v = value
  const certs: Cert[] = source?.certificates ?? []

  // UDP is never encrypted — .NET has no DTLS, and the backend refuses a UDP endpoint marked encrypted rather
  // than send plaintext under a descriptor reporting encryption. So for UDP the form neither offers the flag nor
  // carries it: hiding the checkbox alone would leave a value set under TCP, or a stale saved default, reaching
  // that refusal with no control left to clear it.
  const encryptable = v.protocol !== 'Udp'
  const encrypted = encryptable && !!v.encrypted

  useEffect(() => {
    if (encrypted && source === null) {
      Api.certificates()
        .then((found) => {
          setSource(found)
          setCertsUnavailable(false)
          setCertsCause(null)
        })
        .catch((err: unknown) => {
          reportError('reading the certificate store failed', err)
          setCertsUnavailable(true)
          setCertsCause(err)
        })
    }
  }, [encrypted, source])

  const set = (patch: Partial<TransportOptions>) => {
    const next = { ...v, ...patch }
    onChange(next.protocol === 'Udp' ? { ...next, encrypted: false } : next)
  }

  return (
    <div className="grid grid-cols-2 gap-3 text-sm">
      <Field label={t('protocol')}>
        <Select
          aria-label={t('protocol')}
          data-testid="protocol"
          value={v.protocol}
          onChange={(e) => set({ protocol: e.target.value as Protocol })}
        >
          {['Tcp', 'Udp', 'Http'].map((p) => (
            <option key={p} value={p}>
              {transportLabel(p)}
            </option>
          ))}
        </Select>
      </Field>

      {v.protocol === 'Tcp' && (
        <Field label={t('role')}>
          <Select
            aria-label={t('role')}
            data-testid="role"
            value={v.role}
            onChange={(e) => set({ role: e.target.value as TransportRole })}
          >
            <option value="Client">{t('roles.Client')}</option>
            <option value="Server">{t('roles.Server')}</option>
          </Select>
        </Field>
      )}

      {v.role === 'Client' && (
        <Field label={t('host')}>
          <Input
            aria-label={t('host')}
            data-testid="host"
            placeholder={t('hostPlaceholder')}
            value={v.host ?? ''}
            onChange={(e) => set({ host: e.target.value })}
          />
        </Field>
      )}

      <Field label={t('port')}>
        <NumberInput
          aria-label={t('port')}
          data-testid="port"
          min="0"
          max="65535"
          step="1"
          value={v.port ?? 0}
          onValueChange={(port) => set({ port: Math.trunc(port) })}
        />
      </Field>

      {v.protocol === 'Http' && (
        <Field label={t('path')}>
          <Input
            aria-label={t('path')}
            data-testid="httpPath"
            value={v.httpPath ?? '/hl7'}
            onChange={(e) => set({ httpPath: e.target.value })}
          />
        </Field>
      )}

      {v.protocol !== 'Http' && (
        <Field label={t('framing')}>
          <Select
            aria-label={t('framing')}
            data-testid="framing"
            value={v.framing}
            onChange={(e) => set({ framing: e.target.value as Framing })}
          >
            {['Mllp', 'Raw'].map((f) => (
              <option key={f} value={f}>
                {transportLabel(f)}
              </option>
            ))}
          </Select>
        </Field>
      )}

      {encryptable && (
        <Checkbox
          className="col-span-2"
          aria-label={t('encrypted')}
          data-testid="encrypted"
          label={t('encrypted')}
          checked={encrypted}
          onChange={(e) => set({ encrypted: e.target.checked })}
        />
      )}

      {/*
        The third state, and the one an empty picker most needs. "Nothing is installed" and "this platform reads
        a directory, and that directory is empty" look identical in a list of zero certificates — so where the
        source is a directory, say which one. On the OS store there is no path worth showing and `location` is
        null, so nothing renders.
      */}
      {encrypted && !certsUnavailable && source?.kind === 'Files' && source.location && (
        <p className="col-span-2 text-xs text-muted">
          {t('certsFromDirectory', { path: source.location })}
        </p>
      )}
      {encrypted && certsUnavailable && (
        <p className="col-span-2 text-xs text-err">
          {failureText(certsCause, t('certsUnavailable'))}
        </p>
      )}
      {encrypted && (
        <>
          <Field
            className="col-span-2"
            label={t(v.role === 'Server' ? 'serverCert' : 'serverCertOptional')}
          >
            {/*
              One control, two jobs, and they are not the same field. In Server role this chooses which
              certificate to *present*, so the value is the source's own id — a thumbprint from the OS store, a
              file name from a directory. In Client role it names the thumbprint the peer must present, so the
              value is the certificate's identity. Under a store those are the same string, which is why one
              field did both until a second source existed.
            */}
            <Select
              aria-label={t('serverCert')}
              data-testid="serverCert"
              value={
                (v.role === 'Server' ? v.serverCertificateId : v.expectedServerThumbprint) ?? ''
              }
              onChange={(e) =>
                set(
                  v.role === 'Server'
                    ? { serverCertificateId: e.target.value || null }
                    : { expectedServerThumbprint: e.target.value || null },
                )
              }
            >
              <option value="">{t('none')}</option>
              {certs.map((c) => (
                <option key={c.id} value={v.role === 'Server' ? c.id : c.thumbprint}>
                  {c.subject} — {c.notAfter?.slice?.(0, 10)}
                </option>
              ))}
            </Select>
          </Field>
          <Field label={t('clientCert')}>
            <Select
              aria-label={t('clientCert')}
              data-testid="clientCert"
              value={v.clientCertificateId ?? ''}
              onChange={(e) => set({ clientCertificateId: e.target.value || null })}
            >
              <option value="">{t('none')}</option>
              {certs.map((c) => (
                <option key={c.id} value={c.id}>
                  {c.subject}
                </option>
              ))}
            </Select>
          </Field>
          {v.role === 'Server' ? (
            <>
              <Checkbox
                aria-label={t('requireClientCert')}
                data-testid="requireClientCert"
                label={t('requireClientCert')}
                checked={!!v.requireClientCert}
                onChange={(e) => set({ requireClientCert: e.target.checked })}
              />
              {/*
                Requiring a certificate admits *any* certificate; this is what says whose. The value is the
                certificate's own thumbprint, compared against what the client presents — never the source's id,
                which under a directory of PEM files is a file name that would match no peer. The unpinned option
                says what it means, so "any certificate" is a choice the operator can see rather than a default
                they have to know about.
              */}
              {v.requireClientCert && (
                <Field className="col-span-2" label={t('expectedClientCert')}>
                  <Select
                    aria-label={t('expectedClientCert')}
                    data-testid="expectedClientCert"
                    value={v.expectedClientThumbprint ?? ''}
                    onChange={(e) => set({ expectedClientThumbprint: e.target.value || null })}
                  >
                    <option value="">{t('anyClientCert')}</option>
                    {certs.map((c) => (
                      <option key={c.id} value={c.thumbprint}>
                        {c.subject} — {c.notAfter?.slice?.(0, 10)}
                      </option>
                    ))}
                  </Select>
                </Field>
              )}
            </>
          ) : (
            <Checkbox
              aria-label={t('validateServerCert')}
              data-testid="validateServerCert"
              label={t('validateServerCert')}
              checked={v.validateServerCertificate !== false}
              onChange={(e) => set({ validateServerCertificate: e.target.checked })}
            />
          )}
        </>
      )}
    </div>
  )
}
