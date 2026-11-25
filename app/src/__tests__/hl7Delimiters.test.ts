import { describe, it, expect } from 'vitest'
import { DEFAULT_DELIMITERS, detectDelimiters } from '../shared/hl7Delimiters.js'

// Expected values are independent literals rather than DEFAULT_DELIMITERS: asserting the constant against
// itself would pass whatever the constant became.
describe('detectDelimiters', () => {
  it('reads the standard set from an ordinary header', () => {
    expect(detectDelimiters('MSH|^~\\&|SendApp|SendFac')).toEqual({
      field: '|',
      component: '^',
      repetition: '~',
      escape: '\\',
      subcomponent: '&',
    })
  })

  it('reads a message that declares an entirely different set', () => {
    // The whole point of MSH-1/MSH-2: the message declares its own delimiters and the reader honours them.
    // Nothing here is the standard character, so a hardcoded reader fails every position at once.
    expect(detectDelimiters('MSH!@#$%!SendApp!SendFac')).toEqual({
      field: '!',
      component: '@',
      repetition: '#',
      escape: '$',
      subcomponent: '%',
    })
  })

  it('falls back per position when MSH-2 is short', () => {
    // Two encoding characters given, so repetition/escape/subcomponent each take their own default rather than
    // the whole set reverting — which is what the backend's DetectEncoding does, position by position.
    expect(detectDelimiters('MSH|@#|SendApp')).toEqual({
      field: '|',
      component: '@',
      repetition: '#',
      escape: '\\',
      subcomponent: '&',
    })
  })

  it('takes four characters when MSH-2 is never terminated', () => {
    // A truncated header with no second separator: read up to four and stop, rather than swallowing the rest.
    expect(detectDelimiters('MSH|^~\\&abcdef')).toEqual({
      field: '|',
      component: '^',
      repetition: '~',
      escape: '\\',
      subcomponent: '&',
    })
  })

  it('defaults when the text does not begin with a header at all', () => {
    // The viewer shows what it is given, which may be a fragment starting mid-message. Guessing delimiters from
    // a PID would be worse than assuming the standard ones.
    expect(detectDelimiters('PID|1||12345')).toEqual({
      field: '|',
      component: '^',
      repetition: '~',
      escape: '\\',
      subcomponent: '&',
    })
  })

  it('defaults when there is not enough text to carry a delimiter declaration', () => {
    expect(detectDelimiters('MSH|^~')).toEqual(DEFAULT_DELIMITERS)
    expect(detectDelimiters('')).toEqual(DEFAULT_DELIMITERS)
  })
})
