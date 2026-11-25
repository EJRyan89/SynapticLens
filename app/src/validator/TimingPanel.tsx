import { useTranslation } from 'react-i18next'
import { ListButton, Panel } from '../shared/ui/index.js'
import { messageNumber } from '../shared/messageNumber.js'
import type { components } from '../api/schema'

type DeviceTimeline = components['schemas']['DeviceTimeline']

/**
 * How regularly one device sent, and the silences worth looking at.
 *
 * Shown for the device `DevicePanel` has selected rather than for all of them at once — timing is a per-device
 * question, and a table per device would be a wall nobody reads.
 *
 * **"No data" is decided from the message count, never from the numbers.** `GapReport.Empty` is all zeros, and a
 * device whose messages share a timestamp measures exactly that: every gap really is 0ms. MSH-7 is
 * second-precision, so anything sending faster than 1/s lands there routinely. Reading absence off the values
 * would report a real measurement as missing — the two states are different true statements and only
 * `messageCount` separates them. `MessagesSharingATimestampAreIndistinguishableFromNoDataAtAll` pins the collision
 * on the backend.
 *
 * The suspected-missing count is **always shown with the interval it assumes**, because that is what it divides
 * by: for a device that is not periodic the modal interval is meaningless and so is the count. Naming it lets a
 * reader dismiss it; the alternative was hiding the count behind an invented periodicity threshold, which would
 * have been a magic number with nothing behind it.
 *
 * No count here reads `N errors` — see the decision row in `design.md` §4; the smoke pair matches the zero form.
 */
export default function TimingPanel({
  device,
  onOpenMessage,
}: {
  device: DeviceTimeline
  onOpenMessage: (sourceIndex: number) => void
}) {
  const { t } = useTranslation('validator')
  const gaps = device.gaps

  return (
    <Panel className="space-y-2 p-2">
      <div className="flex items-baseline gap-2">
        <span className="text-sm font-medium">{t('timing.title')}</span>
        <span className="truncate font-mono text-xs text-muted">{device.deviceKey}</span>
      </div>

      {device.messageCount < 2 ? (
        <p className="text-xs text-muted">{t('timing.notEnough')}</p>
      ) : (
        <>
          <dl className="grid grid-cols-5 gap-1 text-xs">
            <Stat label={t('timing.min')} value={gaps.minMs} testId="gap-min" />
            <Stat label={t('timing.median')} value={gaps.medianMs} testId="gap-median" />
            <Stat label={t('timing.p95')} value={gaps.p95Ms} testId="gap-p95" />
            <Stat label={t('timing.p99')} value={gaps.p99Ms} testId="gap-p99" />
            <Stat label={t('timing.max')} value={gaps.maxMs} testId="gap-max" />
          </dl>

          <p className="text-xs text-muted">
            {t('timing.spread', {
              mean: Math.round(gaps.meanMs),
              stdDev: Math.round(gaps.stdDevMs),
            })}
          </p>

          <p className="text-xs text-muted" data-testid="suspected-missing">
            {t('timing.suspectedMissing', {
              count: gaps.suspectedMissingCount,
              interval: gaps.modalIntervalMs,
            })}
          </p>

          {gaps.outliers.length > 0 && (
            <div className="space-y-0.5">
              <div className="text-xs text-muted">{t('timing.outliers')}</div>
              <ul className="space-y-0.5">
                {gaps.outliers.map((outlier, i) => (
                  <li key={`${outlier.afterDevicePosition}-${outlier.gapMs}`}>
                    {/* No `selected` — an outlier row is an action, not one of a set, so it carries no
                        aria-pressed. */}
                    <ListButton
                      data-testid={`outlier-${i}`}
                      // Resolved through the device's own indices: afterDevicePosition counts this device's
                      // messages, while the viewer takes a position in the source. Passing it straight through
                      // would open a real message that is the wrong one.
                      onClick={() =>
                        onOpenMessage(device.messageIndices[outlier.afterDevicePosition])
                      }
                    >
                      <span className="flex items-baseline gap-2">
                        <span className="text-warn">
                          {t('timing.gapOf', { ms: outlier.gapMs })}
                        </span>
                        <span className="ml-auto shrink-0 font-mono text-muted">
                          #{messageNumber(device.messageIndices[outlier.afterDevicePosition])}
                        </span>
                      </span>
                    </ListButton>
                  </li>
                ))}
              </ul>
            </div>
          )}
        </>
      )}
    </Panel>
  )
}

function Stat({ label, value, testId }: { label: string; value: number; testId: string }) {
  return (
    <div>
      <dt className="text-muted">{label}</dt>
      <dd className="font-mono" data-testid={testId}>
        {Math.round(value)}
      </dd>
    </div>
  )
}
