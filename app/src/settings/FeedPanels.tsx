import { useTranslation } from 'react-i18next'
import { useSettings } from './settingsContext.js'
import { Field, NumberInput, Select } from '../shared/ui'
import { FeedColumnsConfig, type ColumnOption } from './FeedColumnsConfig.jsx'
import { copyColumnsAcross } from '../shared/feedColumns.js'
import {
  DEFAULT_FEED_BUFFER,
  type FeedBufferPolicy,
  type FeedBufferMode,
} from '../shared/feedBuffer.js'
import { Section } from './SettingsSection.jsx'

/**
 * Feed presentation, shared by the Simulator and Receiver tabs.
 *
 * Both panels are parameterised by settings path and column registry rather than duplicated per domain — the
 * Simulator ⇄ Receiver parity rule in CLAUDE.md says anything not direction-specific is shared, and none of
 * this is: the two differ only in which registry they offer and which path they write.
 */

/**
 * A feed's column configurator. Column *labels* come from the `feed` namespace (their single source), the
 * chrome from `settings`; the registry (`SENT_COLUMNS`/`RECEIVED_COLUMNS`) is the same one the feed renders
 * from, so the offered columns can't drift from the shown ones. Copying from the other domain keeps only the
 * columns this one has — nothing is exclusive to one side today, but the registries may diverge again.
 */
export function FeedColumnsPanel({
  columnsPath,
  registry,
  defaults,
  otherPath,
  copyFromOtherLabel,
}: {
  columnsPath: string
  registry: { id: string; labelKey: string }[]
  defaults: string[]
  otherPath: string
  copyFromOtherLabel: string
}) {
  const { get, set } = useSettings()
  const { t } = useTranslation('settings')
  const { t: tf } = useTranslation('feed')
  // Column labels resolve against the feed catalogue, not settings — the checker keys off the explicit prefix.
  // i18n-keys: feed:columns.sent feed:columns.received feed:columns.messageTime feed:columns.controlId
  // i18n-keys: feed:columns.sender feed:columns.receiver feed:columns.patientId
  // i18n-keys: feed:columns.type feed:columns.bytes feed:columns.ack
  const options: ColumnOption[] = registry.map((c) => ({ id: c.id, label: tf(c.labelKey) }))

  // Copy the other domain's visible columns, keeping only the ones this domain has (its registry is the filter).
  const copyFromOther = () => {
    const copied = copyColumnsAcross(registry, get(otherPath, []) as string[])
    if (copied.length > 0) {
      set(columnsPath, copied)
    }
  }

  return (
    <Section title={t('sections.feedColumns')} description={t('feedColumnsHint')}>
      <FeedColumnsConfig
        options={options}
        value={get(columnsPath, defaults) as string[]}
        defaults={defaults}
        onChange={(ids) => set(columnsPath, ids)}
        onCopyFromOther={copyFromOther}
        copyFromOtherLabel={copyFromOtherLabel}
      />
    </Section>
  )
}

// Which policy field + unit label each bounding mode edits. `unlimited` has no value field.
const BUFFER_VALUE_FIELDS: Record<
  Exclude<FeedBufferMode, 'unlimited'>,
  { key: 'messages' | 'minutes' | 'megabytes'; unitKey: string; integer: boolean }
> = {
  messages: { key: 'messages', unitKey: 'feedBuffer.units.messages', integer: true },
  time: { key: 'minutes', unitKey: 'feedBuffer.units.minutes', integer: false },
  memory: { key: 'megabytes', unitKey: 'feedBuffer.units.megabytes', integer: false },
}

/**
 * A feed's retention control: bound the live-feed buffer by messages, time, memory, or not at all. All three
 * bound values are stored, so switching modes preserves each mode's last value; only the active mode's value
 * field is shown.
 */
export function FeedBufferPanel({ bufferPath }: { bufferPath: string }) {
  const { get, set } = useSettings()
  const { t } = useTranslation('settings')
  const policy = get(bufferPath, DEFAULT_FEED_BUFFER) as FeedBufferPolicy
  const update = (patch: Partial<FeedBufferPolicy>) => set(bufferPath, { ...policy, ...patch })
  // i18n-keys: feedBuffer.units.messages feedBuffer.units.minutes feedBuffer.units.megabytes
  const field = policy.mode === 'unlimited' ? null : BUFFER_VALUE_FIELDS[policy.mode]

  return (
    <Section title={t('sections.feedBuffer')} description={t('feedBufferHint')}>
      <div className="grid grid-cols-2 gap-2">
        <Field label={t('feedBuffer.mode')}>
          <Select
            aria-label={t('feedBuffer.mode')}
            value={policy.mode}
            onChange={(e) => update({ mode: e.target.value as FeedBufferMode })}
          >
            {/* i18n-keys: feedBuffer.modes.unlimited feedBuffer.modes.messages feedBuffer.modes.time feedBuffer.modes.memory */}
            {(['unlimited', 'messages', 'time', 'memory'] as const).map((m) => (
              <option key={m} value={m}>
                {t(`feedBuffer.modes.${m}`)}
              </option>
            ))}
          </Select>
        </Field>
        {field && (
          <Field label={t(field.unitKey)}>
            {/* Keyed by the bound it edits, so a draft typed in one mode is not carried into the next. Nothing
                here holds the value to one or more: `0` is a prefix of `0.5`, and `trimFeedBucket` is what keeps
                a feed from blanking under a bound below one. */}
            <NumberInput
              key={field.key}
              min="1"
              step={field.integer ? '1' : 'any'}
              aria-label={t(field.unitKey)}
              value={policy[field.key]}
              onValueChange={(n) => update({ [field.key]: field.integer ? Math.trunc(n) : n })}
            />
          </Field>
        )}
      </div>
    </Section>
  )
}
