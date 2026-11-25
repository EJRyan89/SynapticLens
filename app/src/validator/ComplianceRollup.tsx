import { useTranslation } from 'react-i18next'
import { Panel } from '../shared/ui/index.js'
import type { components } from '../api/schema'

type ComplianceSummary = components['schemas']['ComplianceSummary']

/**
 * The set-level view of a verdict: how many messages conform, broken down by message type.
 *
 * Deliberately shows what the per-message findings *cannot*. Pass/fail counts and per-rule totals are derivable
 * from the findings themselves — a `ValidationResult` carries its message index, severity and rule — but the
 * message type and the sending device are not on a finding at all, so a breakdown by either has to come from the
 * analyser. That is the reason this reads a second endpoint rather than grouping what is already on screen.
 *
 * **Devices are `DevicePanel`'s, not this panel's.** This listed the non-compliant ones until that panel existed;
 * it now lists every device with the failing ones marked, which strictly contains the old list and is selectable
 * besides. Two lists of device names would have been one fact rendered twice, free to drift.
 *
 * **Its wording deliberately avoids "N errors".** The findings panel below owns that phrase, and the
 * Generator→Validator smoke pair locates the verdict by matching it exactly; repeating it here would match twice
 * and fail the pair on strict mode. Counting *messages* rather than *errors* is also the more honest label for
 * what this is.
 */
export default function ComplianceRollup({ compliance }: { compliance: ComplianceSummary }) {
  const { t } = useTranslation('validator')
  // No `?? {}` here: it is required and non-nullable in the generated contract, so a fallback could never fire —
  // and if the contract ever loosened, it would quietly render an empty rollup instead of failing the typecheck.
  // An absent breakdown should look absent, not look like a clean one.
  const byType = Object.entries(compliance.byMessageType)
  const total = compliance.pass + compliance.fail

  return (
    <Panel className="space-y-2 p-2">
      <div className="text-sm font-medium">{t('rollup.title')}</div>

      <div className="flex gap-3 text-xs">
        <span className="text-ok">{t('rollup.conforming', { count: compliance.pass })}</span>
        <span className={compliance.fail > 0 ? 'text-err' : 'text-muted'}>
          {t('rollup.nonConforming', { count: compliance.fail })}
        </span>
        <span className="ml-auto text-muted">{t('rollup.ofTotal', { count: total })}</span>
      </div>

      {byType.length > 0 && (
        <table className="w-full text-xs">
          <thead>
            <tr className="text-muted">
              <th scope="col" className="px-1 py-0.5 text-left font-normal">
                {t('rollup.messageType')}
              </th>
              <th scope="col" className="px-1 py-0.5 text-right font-normal">
                {t('rollup.conformingHeader')}
              </th>
              <th scope="col" className="px-1 py-0.5 text-right font-normal">
                {t('rollup.nonConformingHeader')}
              </th>
            </tr>
          </thead>
          <tbody>
            {byType.map(([type, counts]) => (
              <tr key={type} className="border-t border-edge">
                <td className="px-1 py-0.5 font-mono">{type}</td>
                <td className="px-1 py-0.5 text-right">{counts.pass}</td>
                <td
                  className={`px-1 py-0.5 text-right ${counts.fail > 0 ? 'text-err' : 'text-muted'}`}
                >
                  {counts.fail}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </Panel>
  )
}
