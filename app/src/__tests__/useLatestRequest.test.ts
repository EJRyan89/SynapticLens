import { renderHook } from '@testing-library/react'
import { describe, it, expect } from 'vitest'

import { useLatestRequest } from '../shared/useLatestRequest.js'
import { deferred } from '../test/deferred.js'

describe('useLatestRequest', () => {
  it('hands the latest request its answer', async () => {
    const { result } = renderHook(() => useLatestRequest())

    await expect(result.current.begin()(Promise.resolve('answer'))).resolves.toEqual({
      current: true,
      value: 'answer',
    })
  })

  it('withholds an answer that arrives after a later request began', async () => {
    const { result } = renderHook(() => useLatestRequest())
    const first = deferred<string>()
    const earlier = result.current.begin()(first.promise)

    result.current.begin()
    first.resolve('stale')

    await expect(earlier).resolves.toEqual({ current: false })
  })

  it('judges by when the answer arrives, not by when it was asked for', async () => {
    const { result } = renderHook(() => useLatestRequest())
    const turn = result.current.begin()

    expect(turn.current()).toBe(true)
    result.current.supersede()
    expect(turn.current()).toBe(false)
  })

  it('swallows a superseded failure and passes on a current one', async () => {
    const { result } = renderHook(() => useLatestRequest())
    const first = deferred<string>()
    const earlier = result.current.begin()(first.promise)
    const later = result.current.begin()(Promise.reject(new Error('current')))

    first.reject(new Error('stale'))

    await expect(earlier).resolves.toEqual({ current: false })
    await expect(later).rejects.toThrow('current')
  })

  it('withholds every answer once the component is gone', async () => {
    const { result, unmount } = renderHook(() => useLatestRequest())
    const pending = deferred<string>()
    const request = result.current.begin()(pending.promise)

    unmount()
    pending.resolve('too late')

    await expect(request).resolves.toEqual({ current: false })
  })

  it('keeps one identity across renders, so it can sit in a dependency list', () => {
    const { result, rerender } = renderHook(() => useLatestRequest())
    const before = result.current

    rerender()

    expect(result.current).toBe(before)
  })
})
