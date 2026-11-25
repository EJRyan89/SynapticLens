import { renderHook, waitFor } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { useWorkspaceControl } from '../shared/useWorkspaceControl.js'
import { deferred } from '../test/deferred.js'
import { REJECTED_LOADS } from '../test/rejectedLoads.js'

// The control helper the Simulator and Receiver workspaces share. Both suites drive it through a button, which pins
// the wiring; what neither can isolate is the contract itself — that a failed action reaches the error line in the
// reader's words, and that only a successful one refreshes the list it changed. A start that failed must not look
// like one that worked, and these are the cases that say so without a workspace around them.

/** Fresh doubles per test: nothing here is module-level, so nothing can leak from one case into the next. */
function control(fallback = 'Could not do that') {
  const refresh = vi.fn(() => Promise.resolve())
  const setError = vi.fn()
  const { result, rerender } = renderHook(() => useWorkspaceControl(refresh, setError, fallback))
  return {
    run: (op: () => Promise<unknown>) => result.current(op),
    result,
    rerender,
    refresh,
    setError,
  }
}

describe('useWorkspaceControl', () => {
  it('refreshes once the action has succeeded, and not before', async () => {
    const { run, refresh, setError } = control()
    const action = deferred<void>()

    run(() => action.promise)
    // Still in flight: refreshing now would list the instances as they were before the action landed.
    expect(refresh).not.toHaveBeenCalled()

    action.resolve()
    await waitFor(() => expect(refresh).toHaveBeenCalledTimes(1))
    expect(setError).not.toHaveBeenCalled()
  })

  it("puts a named refusal on the error line in the catalogue's words, not the server's", async () => {
    const { run, setError } = control()

    run(() =>
      Promise.reject({
        response: {
          data: { kind: 'UnknownReceiver', params: { id: 'r1' }, detail: 'SERVER ENGLISH' },
        },
      }),
    )

    await waitFor(() => expect(setError).toHaveBeenCalledWith('Receiver "r1" no longer exists.'))
  })

  it('does not refresh after a failed action, so nothing reads as though it worked', async () => {
    const { run, refresh, setError } = control()

    run(() => Promise.reject(REJECTED_LOADS.answeredWithReason.cause))

    await waitFor(() => expect(setError).toHaveBeenCalledTimes(1))
    expect(refresh).not.toHaveBeenCalled()
  })

  it("passes on the server's reason when the refusal names no kind", async () => {
    const { run, setError } = control()

    run(() => Promise.reject(REJECTED_LOADS.answeredWithReason.cause))

    await waitFor(() =>
      expect(setError).toHaveBeenCalledWith('The store is locked by another process.'),
    )
  })

  it("falls back to the caller's sentence when the refusal says nothing", async () => {
    // The caller supplies it because the two workspaces read their fallback from different namespaces.
    const { run, setError } = control('Could not start the receiver')

    run(() => Promise.reject(REJECTED_LOADS.answeredWithoutReason.cause))

    await waitFor(() => expect(setError).toHaveBeenCalledWith('Could not start the receiver'))
  })

  it('says the service is not answering when no response came back at all', async () => {
    const { run, setError } = control()

    run(() => Promise.reject(REJECTED_LOADS.unreachable.cause))

    await waitFor(() =>
      expect(setError).toHaveBeenCalledWith('The SynapticLens service is not answering.'),
    )
  })

  it('reports a refresh that fails after the action succeeded', async () => {
    // `refresh` is typed `unknown` rather than `void` so its promise is chained, not dropped — which is what
    // puts a failed re-list on the error line instead of an unhandled rejection.
    const { run, refresh, setError } = control()
    refresh.mockImplementationOnce(() => Promise.reject(REJECTED_LOADS.answeredWithReason.cause))

    run(() => Promise.resolve())

    await waitFor(() =>
      expect(setError).toHaveBeenCalledWith('The store is locked by another process.'),
    )
  })

  it('keeps one identity across renders while its inputs are stable', () => {
    // Both workspaces hand the result to buttons on every row; a fresh closure per render would change every
    // one of those handlers' identity each time the list refreshes.
    const { result, rerender } = control()
    const first = result.current

    rerender()

    expect(result.current).toBe(first)
  })
})
