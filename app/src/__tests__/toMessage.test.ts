import { describe, it, expect } from 'vitest'
import { toMessage } from '../shared/toMessage.js'

const FALLBACK = 'Something went wrong.'

/** An axios-shaped failure: the response body is `data`, and axios always sets its own English `message`. */
const failed = (data: unknown) => ({
  response: { status: 400, data },
  message: 'Request failed with status code 400',
})

describe('toMessage', () => {
  it('shows a plain-string body as written', () => {
    expect(toMessage(failed('Build a schedule before starting.'), FALLBACK)).toBe(
      'Build a schedule before starting.',
    )
  })

  it('shows the detail of an RFC 9457 problem body', () => {
    // How the API reports a refusal: the sentence written for the user is `detail`.
    const problem = {
      type: 'https://tools.ietf.org/html/rfc9110#section-15.5.10',
      title: 'Conflict',
      status: 409,
      detail: 'Build a schedule before starting.',
    }

    expect(toMessage(failed(problem), FALLBACK)).toBe('Build a schedule before starting.')
  })

  it('falls back for a problem body with a title but no detail, rather than showing the title', () => {
    // An unexpected 500 and every framework failure carry a title and no detail. The title is generic English
    // ("Internal Server Error", "Conflict") that says nothing the translated fallback does not, in a language
    // the fallback is not tied to.
    const problem = { type: 'about:blank', title: 'Internal Server Error', status: 500 }

    expect(toMessage(failed(problem), FALLBACK)).toBe(FALLBACK)
  })

  it('never shows a body as JSON', () => {
    // `JSON.stringify` of a body renders braces and keys to a user. An object with no usable detail is a
    // failure with nothing to say, which is exactly what the fallback is for.
    const shown = toMessage(failed({ errors: { spec: ['required'] }, detail: '   ' }), FALLBACK)

    expect(shown).toBe(FALLBACK)
    expect(shown).not.toContain('{')
  })

  it('falls back for an empty body, instead of showing two quote characters', () => {
    // axios gives `""` for a response with no body. It is not null, so without this it reaches `JSON.stringify`
    // and renders as `""` — every bodiless 500, 405 and framework 400 in a Production launch.
    expect(toMessage(failed(''), FALLBACK)).toBe(FALLBACK)
    expect(toMessage(failed('  \n '), FALLBACK)).toBe(FALLBACK)
    expect(toMessage(failed(undefined), FALLBACK)).toBe(FALLBACK)
  })

  it("does not show axios's own message when a response arrived", () => {
    // "Request failed with status code 400" is framework English about the transport, and the response is
    // what the server had to say. With nothing usable in it, the caller's translated text is the better one.
    expect(toMessage(failed(''), FALLBACK)).not.toContain('status code')
  })

  it("shows the error's own message when no response arrived at all", () => {
    // A network failure or timeout: there is no body to prefer, and the message is the only specific thing.
    expect(toMessage(new Error('Network Error'), FALLBACK)).toBe('Network Error')
  })

  it('falls back when there is nothing specific to say', () => {
    expect(toMessage(undefined, FALLBACK)).toBe(FALLBACK)
    expect(toMessage(null, FALLBACK)).toBe(FALLBACK)
    expect(toMessage({}, FALLBACK)).toBe(FALLBACK)
    expect(toMessage(new Error('   '), FALLBACK)).toBe(FALLBACK)
  })
})
