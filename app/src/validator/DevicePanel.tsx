import { useTranslation } from 'react-i18next'
import { ListButton, Panel } from '../shared/ui/index.js'
import { formatInstantRange } from '../shared/formatInstant.js'
import type { components } from '../api/schema'

type DeviceTimeline = components['schemas']['DeviceTimeline']

/**
 * A measured value, at the precision it was measured to.
 *
 * The contract carries these as numbers, and a mean divides, so an unformatted render shows a tidal volume as
 * `433.33333333333333333333333333`. Trimmed rather than rounded to a fixed place: a heart rate is an integer and
 * a converted litre is `0.35`, and forcing either to two decimals states a precision the device did not.
 */
function format(value: number) {
  return Number(value.toFixed(4)).toString()
}

/**
 * The devices behind a message set, and the way into what each one sent.
 *
 * Devices are grouped by `MSH-3|MSH-4` (plus `PV1-3` when the analyser was asked to include location), which is
 * the analyser's own key — the panel does not re-derive it, so what is listed here is what
 * `ComplianceSummary.NonCompliantDevices` names.
 *
 * **The selection is the point of the panel.** A row carries `messageIndices`, so picking one scopes the findings
 * and the message strip below to that device's traffic. Without that this would be a second table beside a rollup
 * that already counts things; with it, "which box is misbehaving, and what exactly did it send" is two clicks.
 *
 * Two deliberate omissions:
 * - **No error count per device.** `DeviceTimeline` carries no compliance data — `NonCompliantDevices` is a set of
 *   keys with no counts — so a row can be *marked* but not tallied. Just as well: the findings panel below owns
 *   the phrase "N errors" and the Generator→Validator smoke pair locates its verdict by matching it, so a count
 *   here would resolve that query twice and fail the pair on strict mode.
 * - **No gap statistics**, though `timeline.gaps` is right there. Interval spread, outliers and suspected-missing
 *   are the timing view, which needs a display decision this does not: a gap report is meaningful for a
 *   roughly-periodic device and noise for a bursty one.
 *
 * **Observations render only for the selected device**, beneath the list rather than inside a row. A row is a
 * `<button>`, so a table inside one would be a table inside a button; and a per-row summary would repeat for
 * every device the set contains when the question — "what did *this* box actually measure" — is about one.
 */
export default function DevicePanel({
  devices,
  nonCompliant,
  selected,
  onSelect,
}: {
  devices: DeviceTimeline[]
  nonCompliant: string[]
  selected: string | null
  onSelect: (deviceKey: string | null) => void
}) {
  const { t } = useTranslation('validator')
  const failing = new Set(nonCompliant)
  const selectedMetrics = devices.find((d) => d.deviceKey === selected)?.metrics ?? []

  if (devices.length === 0) return null

  return (
    <Panel className="space-y-2 p-2">
      <div className="flex items-baseline gap-2">
        <span className="text-sm font-medium">{t('devices.title')}</span>
        <span className="text-xs text-muted">{t('devices.hint')}</span>
      </div>

      <ul className="space-y-1">
        {devices.map((device) => {
          const isSelected = selected === device.deviceKey
          return (
            <li key={device.deviceKey}>
              <ListButton
                // Toggling rather than a separate "clear" control: the row is the only thing that put the
                // filter on, so it is where a user looks to take it off.
                onClick={() => onSelect(isSelected ? null : device.deviceKey)}
                selected={isSelected}
              >
                <span className="flex items-baseline gap-2">
                  <span className="truncate font-mono" title={device.deviceKey}>
                    {device.deviceKey}
                  </span>
                  {failing.has(device.deviceKey) && (
                    <span className="text-err">{t('devices.nonConforming')}</span>
                  )}
                  <span className="ml-auto shrink-0 text-muted">
                    {t('devices.messages', { count: device.messageCount })}
                  </span>
                </span>
                <span className="mt-0.5 flex items-baseline gap-2 text-muted">
                  <span className="truncate">{Object.keys(device.typeBreakdown).join(', ')}</span>
                  <span className="ml-auto shrink-0">
                    {formatInstantRange(device.first, device.last)}
                  </span>
                </span>
              </ListButton>
            </li>
          )
        })}
      </ul>

      {selectedMetrics.length > 0 && (
        <div className="space-y-1 border-t border-edge pt-2">
          <div className="flex items-baseline gap-2">
            <span className="text-sm font-medium">{t('devices.metrics.title')}</span>
            <span className="text-xs text-muted">{t('devices.metrics.hint')}</span>
          </div>
          <div className="overflow-x-auto">
            <table className="w-full text-xs">
              <thead className="text-muted">
                <tr>
                  <th className="py-1 pr-3 text-left font-normal">{t('devices.metrics.metric')}</th>
                  <th className="py-1 pr-3 text-left font-normal">{t('devices.metrics.unit')}</th>
                  <th className="py-1 pr-3 text-right font-normal">{t('devices.metrics.count')}</th>
                  <th className="py-1 pr-3 text-right font-normal">{t('devices.metrics.min')}</th>
                  <th className="py-1 pr-3 text-right font-normal">{t('devices.metrics.max')}</th>
                  <th className="py-1 text-right font-normal">{t('devices.metrics.mean')}</th>
                </tr>
              </thead>
              <tbody className="font-mono">
                {selectedMetrics.map((m) => (
                  // A metric can appear twice, once per scale its units could not be reconciled onto, so the
                  // unit belongs in the key — the metric code alone is not unique here.
                  <tr key={`${m.metricCode}-${m.unit}`}>
                    <td className="py-0.5 pr-3" title={String(m.metricCode)}>
                      {m.metricName}
                    </td>
                    <td className="py-0.5 pr-3">{m.unit}</td>
                    <td className="py-0.5 pr-3 text-right">{m.count}</td>
                    <td className="py-0.5 pr-3 text-right">{format(m.min)}</td>
                    <td className="py-0.5 pr-3 text-right">{format(m.max)}</td>
                    <td className="py-0.5 text-right">{format(m.mean)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}
    </Panel>
  )
}
