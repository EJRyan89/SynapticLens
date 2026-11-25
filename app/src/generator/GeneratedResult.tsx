import { useTranslation } from 'react-i18next'
import MessageSetResult from '../shared/MessageSetResult.jsx'
import type { Api } from '../api/http.js'
import type { Hl7StandardSetting } from '../settings/settingsContext.js'
import { groupWarningsByPath } from './generationSpec.js'

type Generated = Awaited<ReturnType<typeof Api.generate>>

interface GeneratedResultProps {
  generated: Generated
  /** The version the set was generated under, which the verdict is read against. */
  version: Hl7StandardSetting['version']
}

/** The set just generated: where it landed, what could not be applied, and the validator's verdict on it. */
export default function GeneratedResult({ generated, version }: GeneratedResultProps) {
  const { t } = useTranslation('generator')
  const warningsByPath = groupWarningsByPath(generated.substitutionWarnings)

  return (
    <>
      <div className="mb-2 text-sm" data-testid="generated-name">
        {t('addedToLibrary', { name: generated.name })}
      </div>
      {/* A substitution that could not be applied changed nothing, and without this would say nothing —
          which is indistinguishable from one that worked. Grouped by path because the backend reports
          per message and every message in a generated set has the same structure: one typo'd path in a
          set of 1000 is one mistake, not a thousand findings. */}
      {warningsByPath.length > 0 && (
        <div className="mb-2 text-xs text-warn" data-testid="substitution-warnings">
          <div>{t('substitutions.notApplied')}</div>
          <ul className="list-inside list-disc">
            {warningsByPath.map(({ path, detail, count }) => (
              <li key={path}>
                {path} — {detail}
                {count > 1 && ` ${t('substitutions.andMore', { count: count - 1 })}`}
              </li>
            ))}
          </ul>
        </div>
      )}
      <MessageSetResult
        key={generated.templateId}
        sourceId={generated.templateId}
        messageCount={generated.messageCount}
        results={generated.validationResults}
        version={version}
        targetWarnings={generated.targetWarnings}
      />
    </>
  )
}
