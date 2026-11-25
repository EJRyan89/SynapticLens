import { describe, it, expect, afterEach } from 'vitest'
import i18n from '../i18n/index.js'

// Integration test for the en-XA QA pseudo-locale (now provided by i18next-pseudo, not a bespoke
// transform): switching to it must accent output and keep interpolation working, while `en` is untouched.
afterEach(async () => {
  await i18n.changeLanguage('en') // reset the shared singleton
})

describe('en-XA pseudo-locale', () => {
  it('leaves English output unchanged', () => {
    expect(i18n.t('common:actions.settings')).toBe('Settings')
  })

  it('accents/transforms output when the language is en-XA', async () => {
    await i18n.changeLanguage('en-XA')
    const out = i18n.t('common:actions.settings')
    expect(out).not.toBe('Settings') // transformed…
    expect(out).not.toMatch(/^[\x20-\x7E]+$/) // …with non-ASCII (accented) glyphs
  })

  it('keeps interpolation working under the pseudo-locale', async () => {
    await i18n.changeLanguage('en-XA')
    const out = i18n.t('receiver:stats', { messages: 3, connections: 1 })
    expect(out).toContain('3') // interpolated values still slot in
    expect(out).toContain('1')
  })
})
