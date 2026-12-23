import { renderHook } from '@testing-library/react'
import { describe, it, expect } from 'vitest'
import '../i18n/index.js'
import {
  useFailureReasonText,
  useFailureText,
  TRANSLATED_KINDS,
  UNTRANSLATED_KINDS,
  type FailureKind,
} from '../shared/failureText.js'

/**
 * Representative parameters per kind, written out rather than taken from the app.
 *
 * This is the third opinion on the one link no compiler holds: the backend chooses the parameter *names* and the
 * catalogue chooses the placeholders, and nothing checks the two agree. Naming them here, from the backend's
 * side, is what makes a renamed parameter show up as an unfilled placeholder below rather than as a sentence
 * with a hole in it that every gate calls green.
 */
const PARAMS: Partial<Record<FailureKind, Record<string, string>>> = {
  UnknownWorkspace: { id: '2f1c' },
  UnknownStream: { id: 's1' },
  UnknownTemplate: { id: 't1' },
  UnknownSource: { id: 'src1' },
  UnknownReceiver: { id: 'r1' },
  NoMessageAtIndex: { index: '7', count: '1' },
  ScheduleRequired: { name: 'ADT feed' },
  BlockingTimingWarnings: { name: 'ADT feed' },
  TransportRequired: { name: 'ADT feed' },
  StreamNotStopped: { status: 'Running' },
  StreamNotRunning: { status: 'Idle' },
  ReceiverNotStopped: { status: 'Listening' },
  LibraryDirNotFound: { path: 'C:\\Users\\me\\messages' },
  ConnectFailed: { host: '10.0.0.5', port: '2575' },
  HostRequired: { protocol: 'TCP' },
  HostNotBindable: { host: 'example.com' },
  BindTimedOut: { seconds: '30' },
  MessageTooLarge: { maxBytes: '16777216' },
  EncryptionUnsupported: { protocol: 'UDP' },
  PeerClosed: { remote: '10.0.0.5:2575' },
}

const failureFrom = (kind: string, params?: Record<string, string>, detail?: string) => ({
  response: { data: { kind, params, detail } },
})

const textFor = () => renderHook(() => useFailureText()).result.current

describe('useFailureText', () => {
  it.each(TRANSLATED_KINDS)('composes a complete sentence for %s', (kind) => {
    const text = textFor()(failureFrom(kind, PARAMS[kind], 'the server sentence'), 'fallback')

    // Not the raw key: i18next returns the key itself when the catalogue has no entry, so this is what proves
    // a kind marked translated actually has prose — the record's exhaustiveness cannot see whether the key
    // resolves, only that somebody made a decision about the kind.
    expect(text).not.toBe(`failures.${kind}`)
    // No placeholder left standing, which is the failure mode when a parameter is renamed on one side only.
    expect(text).not.toMatch(/\{\{/)
    expect(text).not.toBe('the server sentence')
    expect(text.trim()).not.toBe('')
  })

  it.each(UNTRANSLATED_KINDS)('shows the server sentence for %s', (kind) => {
    const text = textFor()(failureFrom(kind, undefined, 'the server sentence'), 'fallback')

    expect(text).toBe('the server sentence')
  })

  it('falls back to the server sentence for a kind it has never heard of', () => {
    // An older renderer against a newer API. It must behave exactly as it did before kinds existed rather than
    // rendering a raw key at the user.
    const text = textFor()(
      failureFrom('SomethingAddedLater', undefined, 'the server sentence'),
      'fallback',
    )

    expect(text).toBe('the server sentence')
  })

  it('falls back to the server sentence when there is no kind at all', () => {
    const text = textFor()({ response: { data: { detail: 'the server sentence' } } }, 'fallback')

    expect(text).toBe('the server sentence')
  })

  it("falls back to the caller's own message when the response carries nothing", () => {
    expect(textFor()({ response: { data: '' } }, 'fallback')).toBe('fallback')
  })

  it('prefers its own sentence over the server sentence', () => {
    // The point of the whole feature: a named failure is read in the reader's language even though the server
    // also sent English for it. The detail here is deliberately nothing the catalogue would ever say, because a
    // detail that matched the catalogue's own wording would let this pass with the preference reversed.
    const text = textFor()(
      failureFrom('ScheduleRequired', { name: 'ADT feed' }, 'SERVER ENGLISH'),
      'x',
    )

    expect(text).not.toBe('SERVER ENGLISH')
    expect(text).toBe('Build a schedule for "ADT feed" before starting.')
  })

  it('interpolates a parameter the server sent', () => {
    // The id reaches the sentence from `params`, not by parsing it back out of the server's prose.
    expect(textFor()(failureFrom('UnknownStream', { id: 's9' }), 'x')).toContain('s9')
  })

  // No response at all means the backend is not there to answer, and that is worth one sentence of its own:
  // axios's "Network Error" is English, and says nothing about whose network or what to do.
  describe('when the backend did not answer', () => {
    const unreachable = 'The SynapticLens service is not answering.'

    it('says so for a request that got no response', () => {
      const networkError = { isAxiosError: true, code: 'ERR_NETWORK', message: 'Network Error' }

      expect(textFor()(networkError, 'fallback')).toBe(unreachable)
    })

    it('says so for a request refused before it was sent, because no backend started', async () => {
      const { BackendUnavailableError } = await import('../api/unreachable.js')

      expect(textFor()(new BackendUnavailableError(), 'fallback')).toBe(unreachable)
    })

    it('does not say so for a response that arrived, however bare', () => {
      const answered = { isAxiosError: true, code: 'ERR_BAD_RESPONSE', response: { data: '' } }

      expect(textFor()(answered, 'fallback')).toBe('fallback')
    })
  })
})

const reasonTextFor = () => renderHook(() => useFailureReasonText()).result.current

describe('useFailureReasonText', () => {
  // The same catalogue as a failed request, read from a stream's or a receiver's descriptor. Every translated
  // kind is already proven to have complete prose above; what is left to prove is that this road reaches it.

  it("says a named failure in the catalogue's words, with its parameters", () => {
    const text = reasonTextFor()({
      kind: 'ConnectFailed',
      params: { host: '10.0.0.5', port: '2575' },
      detail: 'SERVER ENGLISH',
    })

    expect(text).not.toBe('SERVER ENGLISH')
    expect(text).toContain('10.0.0.5:2575')
  })

  it("shows the operating system's own text as written when the reason has no kind", () => {
    // Already in the reader's language, so showing it is the answer rather than a gap.
    expect(
      reasonTextFor()({
        kind: null,
        params: {},
        detail: 'Es ist bereits eine Verbindung vorhanden.',
      }),
    ).toBe('Es ist bereits eine Verbindung vorhanden.')
  })

  it('shows the text as written for a kind it has never heard of', () => {
    expect(
      reasonTextFor()({ kind: 'SomethingAddedLater', params: {}, detail: 'the server sentence' }),
    ).toBe('the server sentence')
  })
})
