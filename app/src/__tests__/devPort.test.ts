import net from 'node:net'
import { describe, it, expect } from 'vitest'
import { requestedPort, freePort, resolveDevPort } from '../../scripts/lib/dev-port.mjs'

// The dev launcher picks the port Vite binds and Electron then connects to, and the two must agree — a
// disagreement points the renderer at whatever else is listening, which on this repo means another worktree's
// app looking entirely correct. So precedence and rejection are pinned here rather than discovered at a console.

const HOST = '127.0.0.1'

describe('requestedPort', () => {
  it('reads a port given as a separate argument', () => {
    expect(requestedPort({ argv: ['--port', '5200'] })).toEqual({ port: 5200, source: 'argument' })
  })

  it('reads a port given in the --port=N form', () => {
    expect(requestedPort({ argv: ['--port=5200'] })).toEqual({ port: 5200, source: 'argument' })
  })

  it('reads a port from the environment when no argument is given', () => {
    expect(requestedPort({ env: { SYNAPTICLENS_DEV_PORT: '5300' } })).toEqual({
      port: 5300,
      source: 'environment',
    })
  })

  it('lets the argument win over the environment, because it is the more deliberate of the two', () => {
    const chosen = requestedPort({
      argv: ['--port', '5200'],
      env: { SYNAPTICLENS_DEV_PORT: '5300' },
    })

    expect(chosen).toEqual({ port: 5200, source: 'argument' })
  })

  it('expresses no preference when neither is given', () => {
    expect(requestedPort({ argv: ['--inspect'], env: {} })).toBeNull()
  })

  it('ignores an empty environment variable rather than reading it as a port', () => {
    expect(requestedPort({ env: { SYNAPTICLENS_DEV_PORT: '' } })).toBeNull()
  })

  // Falling back to the default here would start the server somewhere the caller is not looking, which is the
  // failure this whole module exists to prevent.
  it.each([
    { label: 'not a number', argv: ['--port', 'http'] },
    { label: 'zero', argv: ['--port', '0'] },
    { label: 'above the port range', argv: ['--port', '70000'] },
    { label: 'fractional', argv: ['--port', '5173.5'] },
    { label: 'missing after the flag', argv: ['--port'] },
  ])('refuses a port that is $label rather than falling back', ({ argv }) => {
    expect(() => requestedPort({ argv })).toThrow(/not a valid port/)
  })
})

describe('freePort', () => {
  it('returns a port that is actually bindable', async () => {
    const port = await freePort(HOST)

    expect(port).toBeGreaterThan(0)
    await new Promise<void>((resolve, reject) => {
      const server = net.createServer()
      server.once('error', reject)
      server.listen({ host: HOST, port }, () => server.close(() => resolve()))
    })
  })

  // Deliberately not asserting that two calls differ: freePort closes its socket before returning, so whether
  // the OS reuses the number is timing, not contract. A test that depends on that is a flake, and this suite's
  // standing position is that a flake is worse than a gap.
})

describe('resolveDevPort', () => {
  it('assigns a port when the caller expressed no preference', async () => {
    const resolved = await resolveDevPort({ argv: [], env: {}, host: HOST })

    expect(resolved.source).toBe('assigned')
    expect(resolved.port).toBeGreaterThan(0)
  })

  it('does not go near the OS when a port was requested', async () => {
    expect(await resolveDevPort({ argv: ['--port', '5200'], host: HOST })).toEqual({
      port: 5200,
      source: 'argument',
    })
  })
})
