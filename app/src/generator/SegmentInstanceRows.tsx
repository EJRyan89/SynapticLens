import { useTranslation } from 'react-i18next'
import { Field, HelpHint, NumberInput } from '../shared/ui/index.js'
import type { RepeatableSegment } from './generationSpec.js'

interface SegmentInstanceRowsProps {
  /** The repeatable segments the message carries — required ones, and optional ones while ticked. */
  carried: readonly RepeatableSegment[]
  /** The counts asked for so far, keyed by segment id; absent is one. */
  counts: Readonly<Record<string, number>>
  /** Called with `null` when a box is emptied, which is back to the one instance the message carries. */
  onChange: (id: string, count: number | null) => void
}

/**
 * How many of a segment each message carries: three observations in one device report, two next of kin on one
 * admission. Every other control adds a segment or sets a field; this multiplies one the message already has,
 * and each instance is then valued through the field rows by its own path — `OBX[2].5`.
 *
 * What can repeat, and how far, is served with the optional-segment offer rather than decided here: it turns on
 * the published structure, and a bound written in the form would be a second copy of it. The bound becomes the
 * box's `max`, and a count past it still reaches the backend, whose refusal says what the most is.
 */
export default function SegmentInstanceRows({
  carried,
  counts,
  onChange,
}: SegmentInstanceRowsProps) {
  const { t } = useTranslation('generator')

  return (
    <div className="space-y-1 border-t border-edge pt-2">
      <HelpHint title={t('instances.title')}>{t('instances.hint')}</HelpHint>
      {carried.length === 0 ? (
        <p className="text-xs text-muted">{t('instances.none')}</p>
      ) : (
        <div className="grid grid-cols-2 gap-2">
          {carried.map(({ segment, maxInstances }) => (
            // The label is the segment id itself — canonical, so it stays out of the catalogues, as the chips'
            // labels do — with the bound beside it in words.
            <Field
              key={segment}
              label={
                <>
                  {segment}{' '}
                  <span className="text-xs">
                    {maxInstances == null
                      ? t('instances.noLimit')
                      : t('instances.atMost', { max: maxInstances })}
                  </span>
                </>
              }
            >
              <NumberInput
                optional
                min="1"
                max={maxInstances ?? undefined}
                step="1"
                placeholder="1"
                data-testid={`instances-${segment}`}
                value={counts[segment] ?? null}
                onValueChange={(n) => onChange(segment, n === null ? null : Math.trunc(n))}
              />
            </Field>
          ))}
        </div>
      )}
    </div>
  )
}
