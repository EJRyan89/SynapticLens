// @vitest-environment node
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'
import debounced from '../../electron/debouncedSave.cjs'

const { debounceSave } = debounced

// The settings and the tab session reach disk from a timer in the main process, after the renderer's save has
// already resolved — so a write that fails there is the one failure the renderer cannot see for itself, and an
// exception thrown from a timer in the main process is not caught by anything. The same timer is also a window in
// which a quit loses the last change, which is what `flush` closes.

beforeEach(() => {
  vi.useFakeTimers()
})
afterEach(() => {
  vi.useRealTimers()
})

describe('debounceSave', () => {
  it('writes once, with the latest value, after the burst settles', () => {
    const store = { store: {} as unknown }
    let value = 1
    const save = debounceSave(
      () => store,
      () => value,
      () => {},
      250,
    )

    save.schedule()
    value = 2
    save.schedule()
    vi.advanceTimersByTime(249)
    expect(store.store).toEqual({})
    vi.advanceTimersByTime(1)

    expect(store.store).toBe(2)
  })

  it('reports a write that throws, instead of letting it escape the timer', () => {
    const failed = vi.fn()
    const store = {
      set store(_value: unknown) {
        throw new Error('EPERM: operation not permitted')
      },
    }
    const save = debounceSave(
      () => store,
      () => ({}),
      failed,
      250,
    )

    save.schedule()
    expect(() => vi.advanceTimersByTime(250)).not.toThrow()

    expect(failed).toHaveBeenCalledWith(
      expect.objectContaining({ message: 'EPERM: operation not permitted' }),
    )
  })

  it('does nothing before the store exists', () => {
    const failed = vi.fn()
    const save = debounceSave(
      () => null,
      () => ({}),
      failed,
      250,
    )

    save.schedule()
    vi.advanceTimersByTime(250)

    expect(failed).not.toHaveBeenCalled()
  })
})

describe('debounceSave flush', () => {
  const recordingStore = () => {
    const writes: unknown[] = []
    return {
      writes,
      store: {
        set store(value: unknown) {
          writes.push(value)
        },
      },
    }
  }

  it('writes the latest pending value at once, and the timer then writes nothing more', () => {
    // A quit inside the debounce window would otherwise drop the last change: the renderer's save resolved when
    // main held the value in memory, long before the timer.
    const { writes, store } = recordingStore()
    let value = 1
    const save = debounceSave(
      () => store,
      () => value,
      () => {},
      250,
    )

    save.schedule()
    value = 2
    save.schedule()
    save.flush()
    expect(writes).toEqual([2])

    vi.advanceTimersByTime(1000)
    expect(writes).toEqual([2])
  })

  it('writes nothing when nothing is pending', () => {
    const { writes, store } = recordingStore()
    const save = debounceSave(
      () => store,
      () => 1,
      () => {},
      250,
    )

    save.flush()
    expect(writes).toEqual([])

    save.schedule()
    vi.advanceTimersByTime(250)
    save.flush()
    expect(writes).toEqual([1])
  })

  it('reports a write that throws, as the timer would', () => {
    const failed = vi.fn()
    const store = {
      set store(_value: unknown) {
        throw new Error('EPERM: operation not permitted')
      },
    }
    const save = debounceSave(
      () => store,
      () => ({}),
      failed,
      250,
    )

    save.schedule()
    expect(() => save.flush()).not.toThrow()

    expect(failed).toHaveBeenCalledWith(
      expect.objectContaining({ message: 'EPERM: operation not permitted' }),
    )
  })
})
