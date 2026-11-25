import type { WorkspaceTypeInfo } from './workspaceTypes.js'

/**
 * One thing the landing page can offer to open, and the workspace types that can open it.
 *
 * `openIn` exists to answer a question the first draft of this screen could not: a row reading only
 * `adt-admissions.hl7` does not say what clicking it does — Replay? Validate? Something else? So an item names
 * its own actions and the row renders one control per entry, which makes the outcome explicit at the point of
 * choosing.
 *
 * The same field is what keeps the shell out of any one protocol. `Landing` never learns what `.hl7` means, what
 * a message set is, or which workspace suits one — it renders labels and calls back with a type and a source id.
 * A FHIR domain later contributes its own provider and its own `openIn` entries; this file does not change.
 */
export interface RecentItem {
  /** Stable across refreshes — a file path today, so React keys survive a re-list. */
  id: string
  label: string
  /**
   * Secondary line: size, age, whatever the provider thinks identifies it — as parts the page translates and
   * joins, never as finished text. A provider is a `.ts` module, and English composed there is out of reach of
   * both i18n gates and of the pseudo-locale.
   */
  detail: DisplayText[]
  openIn: RecentAction[]
}

/** Text a provider hands the page untranslated: a full i18n key in the default namespace, and what fills it. */
export interface DisplayText {
  key: string
  params?: Record<string, string | number>
}

interface RecentAction {
  type: WorkspaceTypeInfo['type']
  /** i18n key under `landing.actions`, so the verb is the provider's choice but the prose stays translatable. */
  labelKey: string
  /**
   * Resolves the thing into a source id the workspace can be opened with, on click rather than on listing —
   * for a file that means importing it, which is far too expensive to do for every row up front.
   */
  resolve: () => Promise<string>
}

/**
 * A titled group of items on the landing page.
 *
 * `error` is a distinct state from an empty `items`, and keeping them apart is the point: a provider that could
 * not read its store must not render as "you have nothing", which is the empty-collection-as-failure-marker trap
 * in `docs/guidelines/code-review.md` — the certificate picker shipped exactly that bug.
 */
export interface LandingSection {
  id: string
  titleKey: string
  items: RecentItem[]
  error: boolean
  /**
   * What went wrong, when the provider caught something: the page says it in the same words a panel would
   * (`useFailureText`), so a folder that is gone is named as gone. Absent, the page says only that it could not read.
   * Opaque on purpose — the page passes it on and never looks inside, which keeps it as protocol-blind as the rest.
   */
  cause?: unknown
}

/** What a provider is: something that can produce a section, or nothing when it has no business appearing. */
export type LandingSectionProvider = () => Promise<LandingSection | null>
