import { Api } from '../api/http.js'
import type { Hl7StandardSetting } from '../settings/settingsContext.js'
import type { DisplayText, LandingSection, RecentItem } from './landingSections.js'

/** How many rows the panel offers. Beyond this the message library's own browser is the right tool. */
const MAX_ROWS = 6

// Keys carried as data, so `i18n:check` would see them only as reached; declared here so it checks they exist.
// i18n-keys: landing.size.bytes landing.size.kilobytes landing.size.megabytes
// i18n-keys: landing.age.justNow landing.age.minutes landing.age.hours landing.age.days

/**
 * A byte count, coarse enough to tell a capture from a single message.
 */
function sizeText(bytes: number): DisplayText {
  if (bytes < 1024) return { key: 'landing.size.bytes', params: { value: bytes } }
  if (bytes < 1024 * 1024) {
    return { key: 'landing.size.kilobytes', params: { value: Math.round(bytes / 1024) } }
  }
  return { key: 'landing.size.megabytes', params: { value: (bytes / (1024 * 1024)).toFixed(1) } }
}

/**
 * Relative age, coarse on purpose: the point is "is this the one I was just working on", not an audit trail.
 * The amount is `count`, so a language whose units inflect can give each its plural forms.
 */
function ageText(modifiedUtc: string): DisplayText {
  const minutes = Math.max(0, Math.round((Date.now() - new Date(modifiedUtc).getTime()) / 60000))
  if (minutes < 1) return { key: 'landing.age.justNow' }
  if (minutes < 60) return { key: 'landing.age.minutes', params: { count: minutes } }
  const hours = Math.round(minutes / 60)
  if (hours < 24) return { key: 'landing.age.hours', params: { count: hours } }
  return { key: 'landing.age.days', params: { count: Math.round(hours / 24) } }
}

/**
 * The HL7 message library as a landing section — the only place the shell's landing page meets a protocol.
 *
 * This file is the seam, and it is deliberately the *only* one: `Landing.tsx` imports the section type, never
 * this module's knowledge that a source is a `.hl7` file on disk, that importing one is
 * `POST /api/templates {filePath}`, or that a message set is worth replaying and validating. Adding FHIR means
 * adding a sibling of this file to the provider list, which is the same shape `WorkspaceHost`'s `COMPONENTS` map
 * already uses to map a workspace type to a domain component.
 *
 * Why the on-disk library rather than the in-memory source list: `ImportRegistry` is a `ConcurrentDictionary`, so
 * `listTemplates` is empty on every fresh launch. The folder is the only thing that survives a restart, which is
 * exactly what "recent" has to mean here.
 */
export function hl7LibrarySection(
  libraryPath: string,
  standard: Hl7StandardSetting,
): () => Promise<LandingSection | null> {
  return async () => {
    // No folder configured means nothing to be recent about — the section stays away rather than showing an
    // empty state for something the user never set up.
    if (!libraryPath) return null

    const section = (items: RecentItem[], error: boolean, cause?: unknown): LandingSection => ({
      id: 'hl7-library',
      titleKey: 'landing.sections.recentSets',
      items,
      error,
      cause,
    })

    try {
      const files = await Api.listLibrary(libraryPath)
      const recent = [...files]
        .sort((a, b) => Date.parse(b.modifiedUtc) - Date.parse(a.modifiedUtc))
        .slice(0, MAX_ROWS)
        .map<RecentItem>((f) => ({
          id: f.filePath,
          label: f.fileName,
          detail: [sizeText(f.sizeBytes), ageText(f.modifiedUtc)],
          // Importing is deferred to the click: registering every listed file on page load would fill the
          // shared source library with things the user only looked at.
          openIn: [
            {
              type: 'Simulator',
              labelKey: 'replay',
              resolve: async () => (await Api.importFromFile(f.filePath, standard)).templateId,
            },
            {
              type: 'Validator',
              labelKey: 'validate',
              resolve: async () => (await Api.importFromFile(f.filePath, standard)).templateId,
            },
          ],
        }))
      return section(recent, false)
    } catch (cause: unknown) {
      // Reported as a failure, never as an empty list. A folder that cannot be read and a folder with nothing
      // in it are different facts, and only one of them is the user's to fix by importing something. The cause
      // rides along so the page can say which failure — a folder that no longer exists is the common one.
      return section([], true, cause)
    }
  }
}
