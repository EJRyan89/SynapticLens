import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Api } from '../api/http.js'
import StandardPicker from '../shared/StandardPicker.jsx'
import TargetWarnings from '../shared/TargetWarnings.jsx'
import { useWorkspaceControl } from '../shared/useWorkspaceControl.js'
import { useLatestRequest } from '../shared/useLatestRequest.js'
import {
  useSettings,
  DEFAULT_HL7_STANDARD,
  type Hl7StandardSetting,
} from '../settings/settingsContext.js'
import { Button, CollapsiblePanel, Field, NumberInput, Panel, Select } from '../shared/ui/index.js'
import {
  buildGenerationSpec,
  carriedRepeats,
  type AdministrativeSex,
  type ContentField,
  type LocalSegmentRow,
  type SubstitutionRow,
} from './generationSpec.js'
import { useGenerationOffer } from './useGenerationOffer.js'
import { useTargetLabel } from '../shared/conformanceTarget.js'
import { useFailureText } from '../shared/failureText.js'
import ContentFieldsSection from './ContentFieldsSection.jsx'
import OptionalSegmentChips from './OptionalSegmentChips.jsx'
import SegmentInstanceRows from './SegmentInstanceRows.jsx'
import LocalSegmentRows from './LocalSegmentRows.jsx'
import SubstitutionRows from './SubstitutionRows.jsx'
import GeneratedResult from './GeneratedResult.jsx'

type Generated = Awaited<ReturnType<typeof Api.generate>>

/**
 * Synthesize a message set from a spec, and read the validator's verdict on what came out.
 *
 * Showing the findings is not a nicety — the generator exists to emit what the validator requires, and the two
 * read the same structure map to guarantee it. Putting the verdict on screen beside the output is that
 * relationship made checkable by the person using it rather than only by the test suite.
 *
 * The generated set lands in the shared source library on the same path as an import, so it is immediately a
 * Simulator template and a Validator subject with nothing special-casing where it came from.
 */
export default function GeneratorWorkspace() {
  const { t } = useTranslation('generator')
  const { get } = useSettings()
  const [standard, setStandard] = useState<Hl7StandardSetting>(
    () => get('hl7.standard', DEFAULT_HL7_STANDARD) as Hl7StandardSetting,
  )
  const offer = useGenerationOffer(standard)
  const targetLabel = useTargetLabel()
  const failureText = useFailureText()
  const [count, setCount] = useState(5)
  const [intervalMs, setIntervalMs] = useState(1000)
  const [content, setContent] = useState<Partial<Record<ContentField, string>>>({})
  // Held apart from `content` because neither is a free string: the date input yields `YYYY-MM-DD`, which the
  // backend's DateOnly parses, and the sex is one of the contract's own members. That is what makes a value
  // the DTM format constraint or Table 0001 would reject unrepresentable from this form.
  const [birthDate, setBirthDate] = useState('')
  const [sex, setSex] = useState<AdministrativeSex | ''>('')
  const [subs, setSubs] = useState<SubstitutionRow[]>([])
  const [segments, setSegments] = useState<LocalSegmentRow[]>([])
  const [generated, setGenerated] = useState<Generated | null>(null)
  const [error, setError] = useState<string | null>(null)
  // The error is cleared by `generate` itself, for the reason the Validator's is: this runs whenever the op
  // resolves, which a superseded generation does too.
  const control = useWorkspaceControl(() => undefined, setError, String(t('error')))
  // Generate clicked twice shows the set the second click asked for, whichever the backend finishes first.
  const latest = useLatestRequest()

  const generate = async () => {
    const spec = buildGenerationSpec({
      msgType: offer.msgType,
      standard,
      count,
      intervalMs,
      content,
      birthDate,
      sex,
      subs,
      segments,
      optionalSegs: offer.optionalSegs,
      offered: offer.offered,
      repeatable: offer.repeatable,
      instanceCounts: offer.instanceCounts,
    })
    const answer = await latest.begin()(Api.generate({ spec, name: null }))
    if (!answer.current) return
    setError(null)
    setGenerated(answer.value)
  }

  return (
    <div className="flex h-full">
      {/* Two parts: the form scrolls and Generate does not. At the end of the form, Generate sits below whatever
          is expanded above it — message content alone is a dozen fields and five subsections — and every value in
          the form has a working default, so the button is what most visits come for. */}
      <div className="flex w-80 flex-col border-r border-edge">
        {/* text-sm here rather than per field: the Simulator's and Receiver's forms are 14px, and every control
            below inherits it unless it says otherwise, as the subsection hints do. */}
        <div
          data-testid="generator-form"
          className="min-h-0 flex-1 space-y-3 overflow-auto p-3 text-sm"
        >
          {/* Collapsible like "New stream" and "New receiver". Open by default and never folded automatically:
              those fold once a run is live, and a generated set is not a run — collapsing here would get in the
              way of generating, adjusting and generating again. */}
          <CollapsiblePanel title={t('newSet')}>
            <Field label={t('msgType')}>
              <Select
                aria-label={t('msgType')}
                data-testid="msg-type"
                disabled={offer.types.length === 0}
                value={offer.msgType}
                onChange={(e) => offer.setMsgType(e.target.value)}
              >
                {offer.types.map((type) => (
                  <option key={type} value={type}>
                    {type}
                  </option>
                ))}
              </Select>
            </Field>
            {/* Saying so beats an empty dropdown the user has to interpret — and beats the eleven wrong answers
                this offered before the list became target-aware. A request that never came back is reported
                apart from an answer of none: only the second says anything about the target. */}
            {offer.typesUnavailable ? (
              <p className="text-xs text-err">
                {failureText(offer.typesCause, t('typesUnavailable'))}
              </p>
            ) : (
              offer.types.length === 0 && (
                <>
                  <p className="text-xs text-warn">{t('noTypesForTarget')}</p>
                  {/* Why it admits none, where the backend can say. Rendered only here: a target the build cannot
                      honour in some *other* way still offers types, so those warnings arrive with the result and
                      would otherwise appear twice on one screen. */}
                  <TargetWarnings warnings={offer.typeWarnings} />
                </>
              )
            )}
            {/* One type is what the default target, DEC, admits. A picker opening on a single choice reads as a
                fault unless it says why and what to change. */}
            {!offer.typesUnavailable && offer.types.length === 1 && (
              <p className="text-xs text-muted">
                {t('onlyType', { target: targetLabel(standard), type: offer.types[0] })}
              </p>
            )}
            <div className="grid grid-cols-2 gap-2">
              <Field label={t('count')}>
                <NumberInput
                  min="1"
                  step="1"
                  data-testid="count"
                  value={count}
                  onValueChange={(n) => setCount(Math.trunc(n))}
                />
              </Field>
              <Field label={t('intervalMs')}>
                <NumberInput
                  min="0"
                  step="1"
                  value={intervalMs}
                  onValueChange={(n) => setIntervalMs(Math.trunc(n))}
                />
              </Field>
            </div>
          </CollapsiblePanel>

          <Panel className="space-y-2 p-2">
            <div className="text-sm font-medium">{t('target')}</div>
            <p className="text-xs text-muted">{t('targetHint')}</p>
            <StandardPicker value={standard} onChange={setStandard} />
          </Panel>

          {/* Every one of these has a working default that satisfies the IHE routing rules, and the demographics
              default to unvalued — so the form opens collapsed rather than putting a dozen optional boxes in front
              of a one-click generate. */}
          <CollapsiblePanel title={t('messageContent')} defaultCollapsed>
            <ContentFieldsSection
              content={content}
              onContentChange={(field, value) => setContent((c) => ({ ...c, [field]: value }))}
              birthDate={birthDate}
              onBirthDateChange={setBirthDate}
              sex={sex}
              onSexChange={setSex}
            />
            <OptionalSegmentChips
              offered={offer.offered}
              failed={offer.offerFailed}
              cause={offer.offerCause}
              ticked={offer.optionalSegs}
              onToggle={offer.toggleOptionalSeg}
            />
            <SegmentInstanceRows
              carried={carriedRepeats(offer)}
              counts={offer.instanceCounts}
              onChange={offer.setInstanceCount}
            />
            <LocalSegmentRows rows={segments} onChange={setSegments} />
            <SubstitutionRows rows={subs} onChange={setSubs} />
          </CollapsiblePanel>
        </div>

        <div className="shrink-0 space-y-1 border-t border-edge p-3">
          <Button className="w-full" disabled={!offer.msgType} onClick={() => control(generate)}>
            {t('generate')}
          </Button>
          {error && <div className="text-xs text-err">{error}</div>}
        </div>
      </div>

      <div className="min-h-0 flex-1 overflow-auto p-3">
        {generated ? (
          <GeneratedResult generated={generated} version={standard.version} />
        ) : (
          <p className="text-sm text-muted">{t('nothingYet')}</p>
        )}
      </div>
    </div>
  )
}
