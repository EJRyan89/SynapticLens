import { beforeEach, describe, expect, it, vi } from 'vitest'

/**
 * The renderer's half of the API token: it is read from the preload bridge and attached to every request.
 *
 * Worth its own suite because the failure is silent in the direction that matters. A renderer that stopped
 * sending the header would fail every call with a 401 — loud, and caught anywhere. A renderer that *kept*
 * working while the header went missing is impossible; but a renderer that reads the token from somewhere a
 * web page could also reach would look identical to this one and be worth nothing. So what is pinned is where
 * the value comes from, not merely that a header is present.
 */
describe('api token', () => {
  beforeEach(() => {
    vi.resetModules()
    vi.unstubAllGlobals()
  })

  it('reads the token from the preload bridge and sends it as a bearer header', async () => {
    const create = vi.fn(() => ({ get: vi.fn(() => Promise.resolve({ data: [] })) }))
    vi.doMock('axios', () => ({ default: { create } }))
    vi.stubGlobal('window', {
      synapticLens: {
        getBackendPort: () => Promise.resolve(5099),
        getApiToken: () => Promise.resolve('token-from-bridge'),
      },
    })

    const http = await import('../api/http.js')
    await http.Api.listWorkspaces()

    expect(create).toHaveBeenCalledWith(
      expect.objectContaining({
        baseURL: 'http://127.0.0.1:5099',
        headers: expect.objectContaining({ Authorization: 'Bearer token-from-bridge' }),
      }),
    )
  })

  it('refuses every request when Electron reports no backend, rather than guessing a port', async () => {
    // A null port from the bridge means the API never started. The browser fallback port belongs to whatever
    // else is listening there, so a request sent to it is answered by the wrong process or by nobody.
    const create = vi.fn()
    vi.doMock('axios', () => ({ default: { create } }))
    vi.stubGlobal('window', {
      synapticLens: {
        getBackendPort: () => Promise.resolve(null),
        getApiToken: () => Promise.resolve(null),
      },
    })

    const http = await import('../api/http.js')

    const { BackendUnavailableError } = await import('../api/unreachable.js')
    await expect(http.Api.listWorkspaces()).rejects.toBeInstanceOf(BackendUnavailableError)
    expect(create).not.toHaveBeenCalled()
  })

  it('falls back to the build-time value when there is no bridge', async () => {
    // The browser/dev path: no Electron, so the token comes from `VITE_API_TOKEN` in .env.local. Asserted
    // because it is the only path a person configures by hand, and a silent empty token here would present as
    // an unexplained 401 rather than as a missing setting.
    const create = vi.fn(() => ({ get: vi.fn(() => Promise.resolve({ data: [] })) }))
    vi.doMock('axios', () => ({ default: { create } }))
    vi.stubGlobal('window', {})
    vi.stubEnv('VITE_API_TOKEN', 'token-from-env')

    const http = await import('../api/http.js')
    await http.Api.listWorkspaces()

    expect(create).toHaveBeenCalledWith(
      expect.objectContaining({
        headers: expect.objectContaining({ Authorization: 'Bearer token-from-env' }),
      }),
    )
  })
})
