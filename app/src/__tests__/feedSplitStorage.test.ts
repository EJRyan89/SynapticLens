import { describe, it, expect, vi } from 'vitest'
import { createSplitStorage, SPLIT_STORAGE_PREFIX } from '../shared/feedSplitStorage.js'

// A minimal in-memory backing store so the gate is tested without touching real localStorage.
function fakeBacking(seed: Record<string, string> = {}) {
  const map = new Map(Object.entries(seed))
  return {
    store: map,
    getItem: vi.fn((k: string) => map.get(k) ?? null),
    setItem: vi.fn((k: string, v: string) => void map.set(k, v)),
  }
}

describe('createSplitStorage', () => {
  it('reads and writes under the namespaced prefix when persistence is on', () => {
    const backing = fakeBacking({ [`${SPLIT_STORAGE_PREFIX}feed-detail`]: '{"feed":70}' })
    const storage = createSplitStorage(() => true, backing)

    expect(storage.getItem('feed-detail')).toBe('{"feed":70}')
    storage.setItem('feed-detail', '{"feed":55}')
    expect(backing.store.get(`${SPLIT_STORAGE_PREFIX}feed-detail`)).toBe('{"feed":55}')
  })

  it('reads null and drops writes when persistence is off (off == pre-persistence behavior)', () => {
    const backing = fakeBacking({ [`${SPLIT_STORAGE_PREFIX}feed-detail`]: '{"feed":70}' })
    const storage = createSplitStorage(() => false, backing)

    // A previously-saved ratio is ignored, not surfaced...
    expect(storage.getItem('feed-detail')).toBeNull()
    // ...and nothing is written.
    storage.setItem('feed-detail', '{"feed":55}')
    expect(backing.setItem).not.toHaveBeenCalled()
    // ...and the earlier value is left untouched (ignored, not cleared).
    expect(backing.store.get(`${SPLIT_STORAGE_PREFIX}feed-detail`)).toBe('{"feed":70}')
  })

  it('reads the predicate live, so flipping it changes behavior without rebuilding the adapter', () => {
    let on = false
    const backing = fakeBacking({ [`${SPLIT_STORAGE_PREFIX}k`]: 'saved' })
    const storage = createSplitStorage(() => on, backing)

    expect(storage.getItem('k')).toBeNull()
    on = true
    expect(storage.getItem('k')).toBe('saved')
  })
})
