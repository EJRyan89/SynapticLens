import { useTranslation } from 'react-i18next'
import type { components } from '../api/schema'

export type TargetWarning = components['schemas']['TargetWarning']

/**
 * Composes one target warning into a sentence, in the reader's language.
 *
 * The backend deliberately sends no prose — a warning built as English on the server is one that can never be
 * read in another language — so the sentence is assembled from `kind`, `subject` and the version the profile
 * needs. That composition lives here rather than in the component that first needed it, because it has two
 * consumers with different shapes: `TargetWarnings` renders a list of them, and the source-library row needs the
 * same text as a marker's accessible label. Writing it twice is what the duplication gate exists to catch, and
 * the two copies would drift the moment a kind is added.
 *
 * A hook rather than a plain function because the composition needs `useTranslation`, and threading `t` through
 * every caller would just move the coupling somewhere less obvious.
 */
export function useTargetWarningText() {
  const { t } = useTranslation('validation')

  // i18n-keys: targetWarnings.UnknownProfile targetWarnings.UnknownContentModule
  // i18n-keys: targetWarnings.ModuleNotHostedByProfile targetWarnings.ProfileNotDefinedOverVersion
  // i18n-keys: versions.v251 versions.v26
  return (warning: TargetWarning) =>
    t(`targetWarnings.${warning.kind}`, {
      id: warning.subject,
      profile: warning.withinProfile,
      // The version label comes from the same catalogue the target picker reads, so the two cannot disagree
      // about what to call a version.
      version: warning.requiredVersion
        ? t(`versions.${warning.requiredVersion.toLowerCase()}`)
        : undefined,
    })
}

/**
 * A stable key for one warning in a list.
 *
 * `kind` alone repeats when two profiles are unhonoured the same way, and `subject` alone repeats when one id is
 * unhonoured two ways — so the key is the triple that actually identifies an occurrence.
 */
export function targetWarningKey(warning: TargetWarning) {
  return `${warning.kind}:${warning.withinProfile ?? ''}:${warning.subject}`
}
