import type { LayoutStorage } from 'react-resizable-panels'

/** Prefix for the persisted feed/detail split-ratio key, keeping it under the app's localStorage namespace. */
export const SPLIT_STORAGE_PREFIX = 'synapticlens.split.'

/**
 * A `react-resizable-panels` storage adapter that persists the split ratio only while a predicate says so.
 * When `shouldPersist()` is false, reads return `null` (so the layout falls back to the Panels' default sizes)
 * and writes are dropped — making the "off" state byte-for-byte the pre-persistence behavior. A ratio saved
 * while on is left in place when off (ignored, not cleared), so re-enabling restores it.
 */
export function createSplitStorage(
  shouldPersist: () => boolean,
  backing: Pick<Storage, 'getItem' | 'setItem'> = window.localStorage,
): LayoutStorage {
  return {
    getItem: (key) => (shouldPersist() ? backing.getItem(SPLIT_STORAGE_PREFIX + key) : null),
    setItem: (key, value) => {
      if (shouldPersist()) {
        backing.setItem(SPLIT_STORAGE_PREFIX + key, value)
      }
    },
  }
}
