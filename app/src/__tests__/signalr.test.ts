import { describe, it, expect, vi, beforeEach } from 'vitest'

/**
 * A hub connection the test can drive: it records what it was built with, and its lifecycle callbacks can be fired
 * by hand, which is how a dropped or restored connection is simulated.
 */
const withUrl = vi.fn()
let hub: FakeHub
let startResult: () => Promise<void>

class FakeHub {
  state = 'Disconnected'
  readonly on = vi.fn()
  readonly off = vi.fn()
  readonly start = vi.fn(() => {
    this.state = 'Connecting'
    return startResult().then(
      () => {
        this.state = 'Connected'
      },
      (err: unknown) => {
        this.state = 'Disconnected'
        throw err
      },
    )
  })
  reconnecting?: () => void
  reconnected?: () => void
  closed?: () => void
  onreconnecting(cb: () => void) {
    this.reconnecting = cb
  }
  onreconnected(cb: () => void) {
    this.reconnected = cb
  }
  onclose(cb: () => void) {
    this.closed = cb
  }
}

vi.mock('@microsoft/signalr', () => {
  class HubConnectionBuilder {
    withUrl(url: string, options: unknown) {
      withUrl(url, options)
      return this
    }
    withAutomaticReconnect() {
      return this
    }
    build() {
      hub = new FakeHub()
      return hub
    }
  }
  return { HubConnectionBuilder, HubConnectionState: { Disconnected: 'Disconnected' } }
})
vi.mock('../api/http.js', () => ({
  resolveBaseUrl: vi.fn(() => Promise.resolve('http://127.0.0.1:5080')),
  resolveApiToken: vi.fn(() => Promise.resolve('the-token')),
}))

/** A fresh module per test: the connection is module state, and one test's dropped connection is not the next's. */
async function load() {
  vi.resetModules()
  withUrl.mockClear()
  return import('../api/signalr.js')
}

const settle = () => new Promise((resolve) => setTimeout(resolve, 0))

beforeEach(() => {
  startResult = () => Promise.resolve()
})

describe('the hub connection', () => {
  /**
   * The API's CORS policy deliberately has no `AllowCredentials`: nothing here uses cookies, and
   * any-origin plus credentials is the pairing browsers refuse. SignalR's client sends credentials by default, so
   * a connection built without saying otherwise fails its negotiate on CORS from every http origin — Vite in dev,
   * and a browser driving the UI — and no live event (`StreamError`, `MessagesSent`, …) ever arrives. It fails
   * quietly: the subscription is reported and the UI simply stops updating.
   */
  it('negotiates without credentials, and carries the token itself', async () => {
    const { onStreamError } = await load()
    await onStreamError('w1', () => {})

    expect(withUrl).toHaveBeenCalledTimes(1)
    const [url, options] = withUrl.mock.calls[0] as [
      string,
      { withCredentials?: boolean; accessTokenFactory?: () => Promise<string> },
    ]
    expect(url).toBe('http://127.0.0.1:5080/hubs/toolbox')
    expect(options.withCredentials).toBe(false)
    expect(await options.accessTokenFactory?.()).toBe('the-token')
  })
})

// What the status banner reads. A live feed that stopped looks exactly like one with nothing to show, so the
// connection's state is the only way the difference reaches the screen.
describe('the live connection state', () => {
  it('is idle until something subscribes, then connected', async () => {
    const live = await load()
    expect(live.getLiveState()).toBe('idle')

    await live.onMessagesSent('w1', () => {})
    await settle()

    expect(live.getLiveState()).toBe('connected')
  })

  /**
   * The hub does not replay, and that holds for the first connection as much as for a later one: a stream can send,
   * or a receiver take a message in, while the first connection is still negotiating. So the first transition to
   * connected is a reason to re-read like any other.
   */
  it('tells listeners on the first connect, not only when it comes back', async () => {
    const live = await load()
    const connected = vi.fn()
    live.onConnected(connected)

    await live.onMessagesSent('w1', () => {})
    await settle()

    expect(connected).toHaveBeenCalledTimes(1)
  })

  it('follows the automatic reconnect, and tells listeners when it is back', async () => {
    const live = await load()
    await live.onMessagesSent('w1', () => {})
    await settle()
    const back = vi.fn()
    live.onConnected(back)

    hub.reconnecting?.()
    expect(live.getLiveState()).toBe('reconnecting')

    hub.reconnected?.()
    expect(live.getLiveState()).toBe('connected')
    expect(back).toHaveBeenCalledTimes(1)
  })

  it('is disconnected once the automatic reconnect gives up, and reconnect() restarts the same connection', async () => {
    const live = await load()
    const handler = vi.fn()
    await live.onMessagesSent('w1', handler)
    await settle()
    const back = vi.fn()
    live.onConnected(back)

    hub.state = 'Disconnected'
    hub.closed?.()
    expect(live.getLiveState()).toBe('disconnected')

    await live.reconnect()

    expect(hub.start).toHaveBeenCalledTimes(2)
    expect(live.getLiveState()).toBe('connected')
    // The same connection, so the handler registered before the drop is still the one events reach.
    expect(withUrl).toHaveBeenCalledTimes(1)
    expect(back).toHaveBeenCalledTimes(1)
  })

  it('keeps a subscription made while the first start fails, and lets a later reconnect deliver to it', async () => {
    // The first start failing must not poison every later subscription: the handler is registered regardless,
    // and the state says the connection is down rather than the subscription rejecting forever.
    startResult = () => Promise.reject(new Error('negotiate failed'))
    const live = await load()

    await expect(live.onMessagesSent('w1', () => {})).resolves.toBeTypeOf('function')
    await settle()
    expect(hub.on).toHaveBeenCalledWith('MessagesSent', expect.any(Function))
    expect(live.getLiveState()).toBe('disconnected')

    startResult = () => Promise.resolve()
    await live.reconnect()

    expect(live.getLiveState()).toBe('connected')
  })

  it('notifies subscribers of every change, and stops when unsubscribed', async () => {
    const live = await load()
    const seen: string[] = []
    const stop = live.subscribeLiveState(() => seen.push(live.getLiveState()))

    await live.onMessagesSent('w1', () => {})
    await settle()
    hub.reconnecting?.()
    stop()
    hub.reconnected?.()

    expect(seen).toEqual(['connecting', 'connected', 'reconnecting'])
  })
})
