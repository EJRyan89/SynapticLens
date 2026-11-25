import { createContext, useContext } from 'react'
import type { TransportOptions } from '../shared/transportDefaults.js'
import type { FeedBufferPolicy } from '../shared/feedBuffer.js'
import type { CustomTheme } from '../shared/themePalette.js'
import type { CustomThemeSet, NamedCustomTheme } from '../shared/customThemes.js'
import type { PatientIdDisplay } from '../shared/maskPatientId.js'

/**
 * Which palette to paint. `custom` is the user's own, which is a patch over `light` or `dark` rather than a
 * palette of its own — see `shared/themePalette.ts` — so the built-ins remain the only complete palettes and
 * the build-time contrast gate over `index.css` still covers everything nobody has overridden.
 */
export type Theme = 'system' | 'light' | 'dark' | 'custom'
/**
 * What the landing page shows when no workspace is open.
 *
 * `cards` is the workspace types alone; `cardsAndRecent` adds whatever the registered landing providers offer.
 * A named layout rather than a per-section visibility toggle: the sections come from a registry that a future
 * protocol can extend, and one boolean per provider would put the settings panel's shape at the mercy of that
 * registry. Adding a third layout is a deliberate act; adding a provider is not.
 */
export type LandingLayout = 'cards' | 'cardsAndRecent'
export type Language = 'en' | 'en-XA'
/** How a field position renders in the UI: dot (`MSH.7`) or dash (`MSH-7`). Both are understood as equivalent. */
export type FieldPathNotation = 'dot' | 'dash'
/** The HL7 v2.x version SynapticLens targets (matches the backend `Hl7Version` enum names). */
export type Hl7Version = 'V251' | 'V26'
/** IHE PCD DEC ([PCD-01]) — the one profile the default target applies; it brings the PCD common layer with it. */
const DEFAULT_TARGET_PROFILE = 'pcd-dec'

/**
 * One IHE profile applied to a message set: which profile, the Technical Framework revision its constraints
 * come from, and any reusable content modules enabled within it. Revision and content modules are populated as
 * each profile's constraints are sourced (PCD DEC/ACM, the WCM module); the ITI common layer pins neither.
 *
 * @public Named because it is the element type of `Hl7StandardSetting.profiles`, so anyone reading
 * `settings.hl7.standard.profiles` needs it to annotate a local. Nothing imports it by name yet, which is why
 * the tag is here — structural typing means knip cannot tell that apart from dead code.
 */
export interface AppliedProfileSetting {
  /**
   * The catalogue id of the applied profile.
   *
   * A bare `string`, and deliberately not a union of the implemented ids. It was such a union, which made this
   * file a second enumeration of `IheProfileCatalogue` — free to drift, and to drift in the direction that offers
   * a profile the validator does not implement. `GET /api/hl7/profiles` is the vocabulary now, so what a saved
   * target may hold is whatever the build served when it was written.
   */
  profileId: string
  tfRevision?: string | null
  /** Content module ids enabled within this profile — a `string` for the same reason `profileId` is. */
  contentModules?: string[] | null
}

/** The conformance target: a base HL7 version plus the set of IHE profiles applied over it. */
export interface Hl7StandardSetting {
  version: Hl7Version
  profiles: AppliedProfileSetting[]
}

/**
 * The default conformance target — IHE PCD DEC over v2.6 — used as the `hl7.standard` fallback everywhere. DEC
 * because the toolbox's primary use case is the IHE PCD device profiles and DEC (PCD-01) is the transaction they
 * send; v2.6 because DEC is defined over it. Kept in sync with `Hl7Standard.Default` in the backend.
 *
 * DEC applies the PCD common layer, which requires MSH-15/16, so every tab that reads this — the Receiver and the
 * Simulator's acknowledgement check included — reports original-mode traffic as non-conformant until the target is
 * changed. That is the device profiles' position, and the reason the smoke harness pins its own target.
 */
export const DEFAULT_HL7_STANDARD: Hl7StandardSetting = {
  version: 'V26',
  profiles: [{ profileId: DEFAULT_TARGET_PROFILE }],
}

/** App settings: a versioned, hierarchical object (app-wide `common` → module `hl7` → subcomponents). */
export interface Settings {
  version: number
  common: {
    theme: Theme
    /**
     * The user's palettes, kept whether or not `theme` is `custom` so switching away and back discards nothing.
     * An array because `deepMerge` replaces arrays whole — see `CustomThemeSet` for why a map would not do.
     */
    customThemes: NamedCustomTheme[]
    /** The palette `custom` paints, which is also the one the editor shows. */
    activeCustomThemeId: string
    language: Language
    restoreTabsOnLaunch: boolean
    persistFeedSplit: boolean
    landing: { layout: LandingLayout }
  }
  hl7: {
    standard: Hl7StandardSetting
    fieldPathNotation: FieldPathNotation
    patientIdDisplay: PatientIdDisplay
    validator: {
      /** Whether the Validator takes the target a set's messages claim in MSH-21 without asking. */
      applyClaimedTarget: boolean
    }
    simulator: {
      libraryPath: string
      connection: TransportOptions
      feedColumns: string[]
      feedBuffer: FeedBufferPolicy
    }
    receiver: { connection: TransportOptions; feedColumns: string[]; feedBuffer: FeedBufferPolicy }
  }
}

/** The value exposed by SettingsProvider through useSettings(). */
export interface SettingsContextValue {
  settings: Settings
  get: (path: string, fallback?: unknown) => unknown
  set: (path: string, value: unknown) => void
  theme: Theme
  setTheme: (theme: Theme) => void
  /** The active custom palette, resolved — never missing, even when the stored pointer names nothing. */
  customTheme: NamedCustomTheme
  /** Replace the active palette's base and overrides. */
  setCustomTheme: (palette: CustomTheme) => void
  customThemeSet: CustomThemeSet
  /** Replace the list and the pointer together, so neither is ever persisted without the other. */
  setCustomThemeSet: (next: CustomThemeSet) => void
  language: Language
  setLanguage: (language: Language) => void
  restoreTabsOnLaunch: boolean
  setRestoreTabsOnLaunch: (value: boolean) => void
  fieldPathNotation: FieldPathNotation
  setFieldPathNotation: (value: FieldPathNotation) => void
  hl7StandardVersion: Hl7Version
}

export const SettingsContext = createContext<SettingsContextValue | null>(null)

export function useSettings(): SettingsContextValue {
  const ctx = useContext(SettingsContext)
  if (!ctx) throw new Error('useSettings must be used within a SettingsProvider')
  return ctx
}
