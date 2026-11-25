import { useTranslation } from 'react-i18next'
import { useFailureText } from '../shared/failureText.js'
import { Checkbox, HelpHint } from '../shared/ui/index.js'

interface OptionalSegmentChipsProps {
  /** The segments the current target and type publish a position for. */
  offered: readonly string[]
  /** The offer request failed, which is not the same as an empty offer. */
  failed: boolean
  /** What the failed request threw, so the failure is named rather than only noticed. */
  cause: unknown
  ticked: readonly string[]
  onToggle: (id: string) => void
}

/**
 * The first of the two controls that add a segment rather than set a field, and the one that departs least from
 * the published structure: these are positions the target's own profile publishes without requiring, so the
 * structure decides where each lands and the order they are ticked in says nothing. That is why these are chips
 * with no reordering, where the local rows are ordered rows: there, listing order *is* the placement. The offer
 * is served rather than mirrored — it narrows by target *and* message type, and the conditions behind it are the
 * backend's to state once.
 */
export default function OptionalSegmentChips({
  offered,
  failed,
  cause,
  ticked,
  onToggle,
}: OptionalSegmentChipsProps) {
  const { t } = useTranslation('generator')
  const failureText = useFailureText()

  return (
    <div className="space-y-1 border-t border-edge pt-2">
      <HelpHint title={t('optionalSegments.title')}>{t('optionalSegments.hint')}</HelpHint>
      {failed ? (
        <p className="text-xs text-err">{failureText(cause, t('optionalSegments.unavailable'))}</p>
      ) : offered.length === 0 ? (
        <p className="text-xs text-muted">{t('optionalSegments.none')}</p>
      ) : (
        <div className="flex flex-wrap gap-1">
          {offered.map((id) => (
            // The label is the segment id itself — canonical, so it stays out of the catalogues, the same
            // call the target picker makes for a transaction id.
            <Checkbox
              key={id}
              variant="chip"
              label={id}
              checked={ticked.includes(id)}
              data-testid={`optional-${id}`}
              onChange={() => onToggle(id)}
            />
          ))}
        </div>
      )}
    </div>
  )
}
