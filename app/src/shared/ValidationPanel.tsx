import { useMemo, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Panel, Select } from './ui/index.js'
import { formatFieldPath } from './hl7FieldPath.js'
import { messageNumber } from './messageNumber.js'
import type { FieldPathNotation } from '../settings/settingsContext.js'
import type { components } from '../api/schema'

type ValidationResult = components['schemas']['ValidationResult']

/**
 * ValidationResult[] table with severity filtering and counts.
 *
 * `onSelectMessage` makes the message-index cell a button, so a finding leads to the message it is about. Left
 * optional because the live-stream feed already has its own way in — the feed row — and turning the index into a
 * control there would offer a second, worse one.
 *
 * `onSelectFinding` makes the *field path* a button as well, at the finer grain: not just the message but the
 * segment the finding names. Two cells because they answer different questions — "show me this message" and "show
 * me this OBX" — and a device message has twenty of the latter. A finding whose segment is *missing* names no
 * occurrence, so its path stays plain text: there is nothing on screen to lead to.
 */
export default function ValidationPanel({
  results,
  notation = 'dot',
  onSelectMessage,
  onSelectFinding,
}: {
  results: ValidationResult[]
  notation?: FieldPathNotation
  onSelectMessage?: (messageIndex: number) => void
  onSelectFinding?: (result: ValidationResult) => void
}) {
  const { t } = useTranslation('validation')
  // i18n-keys: severity.Error severity.Warning
  const [filter, setFilter] = useState('All')
  const counts = useMemo(
    () => ({
      Error: results.filter((r) => r.severity === 'Error').length,
      Warning: results.filter((r) => r.severity === 'Warning').length,
    }),
    [results],
  )

  const shown = results.filter((r) => filter === 'All' || r.severity === filter)

  return (
    <Panel>
      <div className="flex items-center gap-3 px-3 py-2 border-b border-edge text-sm">
        {/* Coloured only when there is something to count: a clean result is the common case, and "0 errors" in
            red reads as the opposite of what it says. */}
        <span className={counts.Error > 0 ? 'text-err' : 'text-muted'}>
          {t('errors', { count: counts.Error })}
        </span>
        <span className={counts.Warning > 0 ? 'text-warn' : 'text-muted'}>
          {t('warnings', { count: counts.Warning })}
        </span>
        <Select
          aria-label={t('a11y.severityFilter')}
          value={filter}
          onChange={(e) => setFilter(e.target.value)}
          className="ml-auto py-0.5 text-xs"
        >
          <option value="All">{t('filterAll')}</option>
          <option value="Error">{t('severity.Error')}</option>
          <option value="Warning">{t('severity.Warning')}</option>
        </Select>
      </div>
      <table className="w-full text-xs">
        <tbody>
          {shown.map((r, i) => (
            <tr key={i} className="border-b border-edge">
              <td className={`px-2 py-1 ${r.severity === 'Error' ? 'text-err' : 'text-warn'}`}>
                {t(`severity.${r.severity}`)}
              </td>
              <td className="px-2 py-1 text-muted">
                {onSelectMessage ? (
                  <button
                    type="button"
                    className="underline decoration-dotted hover:text-content"
                    title={t('a11y.openMessage', { index: messageNumber(r.messageIndex) })}
                    onClick={() => onSelectMessage(r.messageIndex)}
                  >
                    #{messageNumber(r.messageIndex)}
                  </button>
                ) : (
                  `#${messageNumber(r.messageIndex)}`
                )}
              </td>
              <td className="px-2 py-1">{r.ruleName}</td>
              <td className="px-2 py-1">
                {onSelectFinding && r.segmentOccurrence != null ? (
                  <button
                    type="button"
                    className="underline decoration-dotted hover:text-accent"
                    title={t('a11y.openSegment', {
                      path: formatFieldPath(r.segment, r.fieldIndex, notation, r.segmentOccurrence),
                    })}
                    onClick={() => onSelectFinding(r)}
                  >
                    {formatFieldPath(r.segment, r.fieldIndex, notation, r.segmentOccurrence)}
                  </button>
                ) : (
                  formatFieldPath(r.segment, r.fieldIndex, notation, r.segmentOccurrence)
                )}
              </td>
              <td className="px-2 py-1 text-muted">{r.detail}</td>
            </tr>
          ))}
          {shown.length === 0 && (
            <tr>
              <td className="px-3 py-2 text-muted" colSpan={5}>
                {t('noIssues')}
              </td>
            </tr>
          )}
        </tbody>
      </table>
    </Panel>
  )
}
