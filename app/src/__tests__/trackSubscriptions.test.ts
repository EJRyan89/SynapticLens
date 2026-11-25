import { describe, it, expect, vi } from 'vitest'
import { trackSubscriptions } from '../api/signalr.js'

// Guards the StrictMode double-mount race: hub subscriptions resolve asynchronously, so a cleanup that
// runs before the subscription lands must still end up unsubscribing it — otherwise a stale handler stays
// attached and every event is handled twice (the duplicate-feed bug).
describe('trackSubscriptions', () => {
  it('unsubscribes an already-resolved subscription on cleanup', async () => {
    const off = vi.fn()
    const cleanup = trackSubscriptions([Promise.resolve(off)])
    await Promise.resolve() // let the .then register the unsubscribe

    cleanup()
    expect(off).toHaveBeenCalledTimes(1)
  })

  it('self-unsubscribes a subscription that resolves AFTER cleanup', async () => {
    const off = vi.fn()
    let resolve!: (fn: () => void) => void
    const pending = new Promise<() => void>((r) => (resolve = r))

    const cleanup = trackSubscriptions([pending])
    cleanup() // cleanup runs while the subscription is still pending
    resolve(off) // ...then it finally lands
    await pending
    await Promise.resolve()

    expect(off).toHaveBeenCalledTimes(1)
  })
})
