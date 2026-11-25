import { DEFAULT_HL7_STANDARD, type Settings } from './settingsContext.js'
import { defaultTransport } from '../shared/transportDefaults.js'
import { DEFAULT_SENT_COLUMN_IDS } from '../simulator/liveStreamColumns.js'
import { DEFAULT_RECEIVED_COLUMN_IDS } from '../receiver/receivedStreamColumns.js'
import { DEFAULT_FEED_BUFFER } from '../shared/feedBuffer.js'
import { DEFAULT_CUSTOM_THEME } from '../shared/themePalette.js'
import { DEFAULT_CUSTOM_THEME_ID } from '../shared/customThemes.js'
import { DEFAULT_PATIENT_ID_DISPLAY } from '../shared/maskPatientId.js'

/**
 * Stamped into every persisted blob so a future change has something to key on. There is deliberately **no
 * migration machinery**: nothing has been released, so no settings files exist in the wild to upgrade, and
 * migration steps written for installs that do not exist are untestable guesses. The first real migration bumps
 * this and adds the step it needs.
 */
const SETTINGS_VERSION = 1

/**
 * Hierarchical schema mirroring the product layout: app-wide `common`, then module `hl7`, then subcomponents.
 *
 * The Electron main process seeds a fresh `settings.json` from its own copy, `SETTINGS_DEFAULTS` in
 * `app/electron/settingsStore.cjs`, because CommonJS cannot import this module. `settingsDefaultsParity.test.ts`
 * holds the two equal, so a key added to one side fails the build until it is added to the other.
 */
export const DEFAULT_SETTINGS: Settings = {
  version: SETTINGS_VERSION,
  common: {
    theme: 'system',
    // One unnamed palette to start from. Unnamed rather than "Custom", because a default cannot be translated and
    // the store's CommonJS copy of it cannot reach i18n either; the editor renders an empty name as "Untitled".
    customThemes: [
      {
        id: DEFAULT_CUSTOM_THEME_ID,
        name: '',
        base: DEFAULT_CUSTOM_THEME.base,
        overrides: { ...DEFAULT_CUSTOM_THEME.overrides },
      },
    ],
    activeCustomThemeId: DEFAULT_CUSTOM_THEME_ID,
    language: 'en',
    restoreTabsOnLaunch: false,
    persistFeedSplit: false,
    // Defaults to the fuller page: the landing screen only appears when nothing is open, which is exactly when
    // a way back into recent work is worth the space. `cards` is there for anyone who wants it quiet.
    landing: { layout: 'cardsAndRecent' },
  },
  // libraryPath default is resolved by the Electron main process (it needs %LOCALAPPDATA%); '' here is
  // the browser/dev fallback. `connection` defaults are built from the transport form's blank value so
  // the form and settings can't drift.
  hl7: {
    standard: DEFAULT_HL7_STANDARD,
    fieldPathNotation: 'dot',
    patientIdDisplay: DEFAULT_PATIENT_ID_DISPLAY,
    // Off: a target the messages claim is offered with a button rather than taken, so the operator's choice is
    // never replaced without their seeing it happen.
    validator: { applyClaimedTarget: false },
    simulator: {
      libraryPath: '',
      connection: { ...defaultTransport },
      feedColumns: [...DEFAULT_SENT_COLUMN_IDS],
      feedBuffer: { ...DEFAULT_FEED_BUFFER },
    },
    receiver: {
      connection: { ...defaultTransport, role: 'Server', host: '', port: 8000 },
      feedColumns: [...DEFAULT_RECEIVED_COLUMN_IDS],
      feedBuffer: { ...DEFAULT_FEED_BUFFER },
    },
  },
}
