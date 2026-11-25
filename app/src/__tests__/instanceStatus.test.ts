import { renderHook } from '@testing-library/react'
import { describe, it, expect } from 'vitest'
import i18n from '../i18n/index.js'
import { useInstanceStatusText, type InstanceStatus } from '../shared/instanceStatus.js'

// Every member of both backend enums, written out independently of the map under test: a status the map lost
// would otherwise vanish from the expectation along with it.
const STREAM: InstanceStatus[] = [
  'Idle',
  'Scheduled',
  'Listening',
  'Running',
  'Paused',
  'Stopped',
  'Complete',
  'Error',
]
const RECEIVER: InstanceStatus[] = ['Idle', 'Listening', 'Connected', 'Stopped', 'Error']

describe('useInstanceStatusText', () => {
  it('renders every stream and receiver status from the catalogue', () => {
    const { result } = renderHook(() => useInstanceStatusText())

    for (const status of new Set([...STREAM, ...RECEIVER])) {
      // In English the catalogue's word is the enum's own; what matters is that it came through the
      // catalogue, which a raw key or `undefined` would not.
      expect(result.current(status), status).toBe(status)
    }
  })

  it('reads the word from the catalogue rather than echoing the enum', () => {
    // In English the two are the same word, so the catalogue is given another for this test alone.
    const original = i18n.t('common:status.instance.Listening')
    i18n.addResource('en', 'common', 'status.instance.Listening', 'Lauscht')
    try {
      const { result } = renderHook(() => useInstanceStatusText())
      expect(result.current('Listening')).toBe('Lauscht')
    } finally {
      i18n.addResource('en', 'common', 'status.instance.Listening', original)
    }
  })
})
