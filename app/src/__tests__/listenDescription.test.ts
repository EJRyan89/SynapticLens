import { describe, it, expect } from 'vitest'
import { listenDescription } from '../shared/listenDescription.js'

// What an empty Receiver says about where "Start receiver" will listen, read from the form as it stands. The
// reach is the fact a newcomer gets wrong: a receiver on the default host is on this machine only, and a device on
// the network cannot reach it until someone says so (spec-conformance.md §5.5). Written from that table, not from
// the helper.

const form = (host: string | null, port = 8000, protocol: 'Tcp' | 'Udp' | 'Http' = 'Tcp') => ({
  host,
  port,
  protocol,
})

describe('listenDescription', () => {
  it.each([null, '', '  ', 'localhost', 'LOCALHOST'])(
    'reads host %j as this machine only',
    (host) => {
      expect(listenDescription(form(host))).toEqual({
        key: 'thisMachine',
        params: { protocol: 'TCP', port: 8000 },
      })
    },
  )

  it.each(['+', '*'])('reads host %j as every network interface', (host) => {
    expect(listenDescription(form(host, 2575, 'Http'))).toEqual({
      key: 'everyInterface',
      params: { protocol: 'HTTP', port: 2575 },
    })
  })

  it('names an address it was given', () => {
    expect(listenDescription(form(' 192.168.1.20 ', 2575, 'Udp'))).toEqual({
      key: 'address',
      params: { protocol: 'UDP', port: 2575, address: '192.168.1.20' },
    })
  })
})
