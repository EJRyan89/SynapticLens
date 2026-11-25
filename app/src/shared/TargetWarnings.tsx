import { useTranslation } from 'react-i18next'
import { targetWarningKey, useTargetWarningText, type TargetWarning } from './targetWarningText.js'

/**
 * What the backend could not honour about the conformance target that was asked for.
 *
 * A request-level fact rather than a finding — it belongs to no message in the set, which is why it does not
 * arrive through `ValidationPanel`. The batch it accompanies completed normally; the point is only that part of
 * the target went unapplied, and before this the caller had no way to tell that from a target honoured in full.
 *
 * Shared rather than written once per tab. Both the Generator and the Validator send a target and get a verdict
 * back, so both can be short-changed the same way, and two copies of this list is exactly the shape the
 * duplication gate exists to catch.
 *
 * The sentence itself is composed by `useTargetWarningText`, which the source-library row also uses — the same
 * fact renders as a list here and as a marker there, and only the layout differs.
 */
export default function TargetWarnings({ warnings }: { warnings: readonly TargetWarning[] }) {
  const { t } = useTranslation('validation')
  const textOf = useTargetWarningText()

  if (warnings.length === 0) return null

  return (
    <div className="text-xs text-warn" data-testid="target-warnings">
      <div>{t('targetWarnings.heading')}</div>
      <ul className="list-inside list-disc">
        {warnings.map((warning) => (
          <li key={targetWarningKey(warning)}>{textOf(warning)}</li>
        ))}
      </ul>
    </div>
  )
}
