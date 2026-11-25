import { act, renderHook } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'
import '../i18n/index.js'
import { dismissNotice, getNotices } from '../shared/appNotices.js'
import { useShellAction } from '../workspace/useShellAction.js'

// The shell's tab operations call the API and have no panel of their own. Reported only to the console, a workspace
// card that fails to open does nothing visible when clicked.

afterEach(() => {
  act(() => {
    for (const notice of getNotices()) dismissNotice(notice.id)
  })
})

const run = async (op: Promise<unknown>) => {
  const { result } = renderHook(() => useShellAction())
  await act(async () => {
    result.current('openTabFailed', op)
    await Promise.allSettled([op])
  })
}

describe('useShellAction', () => {
  it('raises a notice naming the failure in the catalogue’s words', async () => {
    await run(
      Promise.reject({
        isAxiosError: true,
        response: { data: { kind: 'UnknownWorkspace', detail: 'SERVER ENGLISH' } },
      }),
    )

    expect(getNotices()).toEqual([
      expect.objectContaining({
        kind: 'openTabFailed',
        detail: 'That workspace is no longer open.',
      }),
    ])
  })

  it('says the service is not answering when there was no response', async () => {
    await run(Promise.reject({ isAxiosError: true, code: 'ERR_NETWORK', message: 'Network Error' }))

    expect(getNotices()[0]?.detail).toBe('The SynapticLens service is not answering.')
  })

  it('falls back to what was thrown when nothing better is known', async () => {
    await run(Promise.reject(new Error('something specific')))

    expect(getNotices()[0]?.detail).toBe('something specific')
  })

  it('raises nothing when the action succeeds', async () => {
    await run(Promise.resolve())

    expect(getNotices()).toEqual([])
  })
})
