import i18n from 'i18next'
import { initReactI18next } from 'react-i18next'
import Pseudo from 'i18next-pseudo'
import common from './locales/en/common.json'
import transport from './locales/en/transport.json'
import validation from './locales/en/validation.json'
import feed from './locales/en/feed.json'
import simulator from './locales/en/simulator.json'
import receiver from './locales/en/receiver.json'
import library from './locales/en/library.json'
import generator from './locales/en/generator.json'
import validator from './locales/en/validator.json'
import settings from './locales/en/settings.json'
import { reportError } from '../shared/reportError.js'

// i18n bootstrap. English is the source locale; `en-XA` is a QA pseudo-locale — the `i18next-pseudo`
// post-processor accents + brackets + pads every string when that language is active (falling back to
// the `en` catalogs), so untranslated/hardcoded text stands out. The seam (fallbackLng + changeLanguage)
// is in place so a real second locale is purely additive: add its `locales/<lng>/*.json` and register it.
// Add a namespace by creating `locales/en/<ns>.json` and registering it in the `en` block below.
//
// Scope rule: only user-facing *prose* belongs in these catalogs. Technical/canonical formatting — e.g.
// `transportLabel` (TCP/UDP/…), which is identical in every language — stays in code, never translated.
const en = {
  common,
  transport,
  validation,
  feed,
  simulator,
  receiver,
  library,
  generator,
  validator,
  settings,
}

const resources = { en }

/**
 * The `en-XA` pseudo-locale is a **QA aid for development**, not a shipping language — end users should never
 * be offered a mode that garbles their UI. `import.meta.env.DEV` is statically replaced by Vite, so in a
 * production build this is `false` and the post-processor, the `en-XA` entry, and the Settings picker option
 * are all tree-shaken away (mirroring the backend compiling `MapOpenApi` out of Release). Gating
 * `supportedLngs`/`postProcess` together also means a stale `common.language: 'en-XA'` carried over from a dev
 * run degrades to plain English in production rather than rendering accented text.
 */
export const PSEUDO_LOCALE_ENABLED = import.meta.env.DEV

const SUPPORTED_LANGUAGES: readonly string[] = PSEUDO_LOCALE_ENABLED ? ['en', 'en-XA'] : ['en']

if (PSEUDO_LOCALE_ENABLED) {
  i18n.use(new Pseudo({ enabled: true, languageToPseudo: 'en-XA', wrapped: true }))
}

i18n
  .use(initReactI18next)
  .init({
    resources,
    lng: 'en',
    fallbackLng: 'en', // en-XA has no catalogs of its own; it resolves to English, then gets pseudo-ized
    supportedLngs: [...SUPPORTED_LANGUAGES],
    postProcess: PSEUDO_LOCALE_ENABLED ? ['pseudo'] : [],
    defaultNS: 'common',
    interpolation: { escapeValue: false }, // React already escapes output
    react: { useSuspense: false }, // resources are bundled/synchronous — no loading boundary needed
    returnNull: false,
  })
  // Resources are bundled, so this realistically cannot fail — but if it ever does, every `t()` renders its raw
  // key and the UI turns to gibberish. That is far too visible a failure to leave as a dropped rejection.
  .catch((err: unknown) =>
    reportError('i18n init failed - the UI will render raw translation keys', err),
  )

export default i18n
