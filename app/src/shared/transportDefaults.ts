// Blank/default transport config. Single source of truth so the settings schema and the form can't drift.
// The enum unions mirror the backend (Protocol/Framing/TransportRole); once the OpenAPI contract types are
// generated (Phase 1) these can be replaced by the generated definitions.
export type Protocol = 'Tcp' | 'Udp' | 'Http'
export type Framing = 'Mllp' | 'Raw'
export type TransportRole = 'Client' | 'Server'

export interface TransportOptions {
  protocol: Protocol
  role: TransportRole
  host: string
  port: number
  httpPath: string
  framing: Framing
  encrypted: boolean
  serverCertificateId: string | null
  expectedServerThumbprint: string | null
  clientCertificateId: string | null
  requireClientCert: boolean
  /** Server role, with `requireClientCert`: the one client certificate admitted. Null admits any. */
  expectedClientThumbprint: string | null
  validateServerCertificate: boolean
}

export const defaultTransport: TransportOptions = {
  protocol: 'Tcp',
  role: 'Client',
  host: '127.0.0.1',
  port: 8000,
  httpPath: '/hl7',
  framing: 'Mllp',
  encrypted: false,
  serverCertificateId: null,
  expectedServerThumbprint: null,
  clientCertificateId: null,
  requireClientCert: false,
  expectedClientThumbprint: null,
  validateServerCertificate: true,
}
