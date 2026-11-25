import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Api } from '../api/http.js'
import SourceLibraryPanel from '../shared/SourceLibraryPanel.jsx'
import StandardPicker from '../shared/StandardPicker.jsx'
import MessageSetResult from '../shared/MessageSetResult.jsx'
import ComplianceRollup from './ComplianceRollup.jsx'
import DevicePanel from './DevicePanel.jsx'
import TimingPanel from './TimingPanel.jsx'
import { useWorkspaceControl } from '../shared/useWorkspaceControl.js'
import { useLatestRequest } from '../shared/useLatestRequest.js'
import {
  useSettings,
  DEFAULT_HL7_STANDARD,
  type Hl7StandardSetting,
} from '../settings/settingsContext.js'
import { Button, Panel } from '../shared/ui/index.js'
import { sameTarget, useTargetLabel } from '../shared/conformanceTarget.js'
import { APPLY_CLAIMED_TARGET } from '../settings/settingsPaths.js'
import type { WorkspaceProps } from '../workspace/workspaceContext.js'

type Source = Awaited<ReturnType<typeof Api.listTemplates>>[number]
type Verdict = Awaited<ReturnType<typeof Api.validateTemplate>>
type Analysis = Awaited<ReturnType<typeof Api.analyse>>

/**
 * Check a message set in the shared source library against a conformance target.
 *
 * The target is seeded from Settings but chosen per run, because comparing one set against two targets is the
 * activity — "clean under the base version; now show me it under DEC". Nothing here is persisted: the library's stored
 * error counts stay the ones from import, and a verdict reached in this tab is an answer to a question, not a
 * new fact about the source.
 */
export default function ValidatorWorkspace({ initialSourceId }: WorkspaceProps) {
  const { t } = useTranslation('validator')
  const { get } = useSettings()
  const [source, setSource] = useState<Source | null>(null)
  const [standard, setStandard] = useState<Hl7StandardSetting>(
    () => get('hl7.standard', DEFAULT_HL7_STANDARD) as Hl7StandardSetting,
  )
  const [verdict, setVerdict] = useState<Verdict | null>(null)
  const [analysis, setAnalysis] = useState<Analysis | null>(null)
  const [device, setDevice] = useState<string | null>(null)
  // Owned here rather than inside MessageSetResult because the timing panel opens messages too, and it sits
  // above that component — two controls onto one selection means the selection cannot live under either.
  const [openIndex, setOpenIndex] = useState<number | null>(null)
  const [error, setError] = useState<string | null>(null)
  // Nothing to refresh, and the error is cleared by `check` itself rather than here: this runs whenever the op
  // resolves, which a superseded check does too, and it would wipe the failure of the check that superseded it.
  const control = useWorkspaceControl(() => undefined, setError, String(t('error')))
  // A check still in flight when the source changes answers for the previous one; only the latest is shown.
  const latest = useLatestRequest()
  // The target the picked source's messages claim in MSH-21 — offered (a button to take it) or, when the setting
  // says so, already taken and said so. At most one of the two is set, and both go when the source or the target
  // changes: either would otherwise describe a choice that is no longer on screen.
  const [claimOffer, setClaimOffer] = useState<Hl7StandardSetting | null>(null)
  const [claimApplied, setClaimApplied] = useState<Hl7StandardSetting | null>(null)
  const targetLabel = useTargetLabel()

  const pickSource = (s: Source) => {
    setSource(s)
    // The previous source's verdict must not survive the switch — it would read as this one's — and neither may
    // one still on its way.
    latest.supersede()
    setVerdict(null)
    setError(null)
    setAnalysis(null)
    setDevice(null)
    setOpenIndex(null)
    setClaimOffer(null)
    setClaimApplied(null)

    const claimed = (s.claimedTarget ?? null) as Hl7StandardSetting | null
    // Nothing to offer when the set claims nothing, or claims exactly what is already chosen.
    if (!claimed || sameTarget(claimed, standard)) return
    if (get(APPLY_CLAIMED_TARGET, false)) {
      setStandard(claimed)
      setClaimApplied(claimed)
    } else {
      setClaimOffer(claimed)
    }
  }

  const chooseTarget = (next: Hl7StandardSetting) => {
    setStandard(next)
    setClaimOffer(null)
    setClaimApplied(null)
  }

  /**
   * One click, two questions about the same set under the same target: what is wrong with each message, and how
   * the set as a whole fares. Both run the validator server-side, so this is a second pass over the messages.
   * Measured rather than assumed: over a generated 1000-message ORU^R01 set the two together cost ~13-21ms warm
   * (~55ms on the first call), and issued together the wall-clock is the slower of the two. Consolidating them
   * into one endpoint would buy that back at the price of one endpoint answering two questions.
   */
  const check = async () => {
    if (!source) return
    const answer = await latest.begin()(
      Promise.all([
        Api.validateTemplate(source.templateId, standard),
        Api.analyse(source.templateId, standard),
      ]),
    )
    if (!answer.current) return
    const [checked, summarised] = answer.value
    setError(null)
    setVerdict(checked)
    setAnalysis(summarised)
    // A device picked against the previous run may not exist in this one, and if it does it is a different set of
    // indices. Clearing is the only answer that cannot be subtly wrong.
    setDevice(null)
    setOpenIndex(null)
  }

  // The selected device's messages, as absolute positions in the source — the same numbering a finding uses and
  // the message endpoint takes. `undefined` (not an empty array) means unnarrowed: an empty array is a real,
  // different answer, namely a device that sent nothing.
  const selected =
    device === null ? null : (analysis?.devices.find((d) => d.deviceKey === device) ?? null)
  const indices = selected?.messageIndices
  const findings =
    indices === undefined
      ? verdict?.validationResults
      : verdict?.validationResults.filter((r) => indices.includes(r.messageIndex))

  return (
    <div className="flex h-full">
      <div className="w-80 space-y-3 overflow-auto border-r border-edge p-3">
        <SourceLibraryPanel
          selectedId={source?.templateId}
          autoSelectId={initialSourceId}
          onSelect={pickSource}
        />
        <Panel className="space-y-2 p-2">
          <div className="text-sm font-medium">{t('target')}</div>
          <p className="text-xs text-muted">{t('targetHint')}</p>
          {/* Above the picker, where it is seen before the chips it would change. */}
          {claimOffer && (
            <div className="flex items-center justify-between gap-2 text-xs">
              <span>{t('claimOffer', { target: targetLabel(claimOffer) })}</span>
              <Button
                variant="secondary"
                size="sm"
                className="shrink-0 whitespace-nowrap"
                onClick={() => chooseTarget(claimOffer)}
              >
                {t('useClaimedTarget')}
              </Button>
            </div>
          )}
          {claimApplied && (
            <p className="text-xs text-muted">
              {t('claimApplied', { target: targetLabel(claimApplied) })}
            </p>
          )}
          <StandardPicker value={standard} onChange={chooseTarget} />
          <Button className="w-full" disabled={!source} onClick={() => control(check)}>
            {t('validate')}
          </Button>
          {error && <div className="text-xs text-err">{error}</div>}
        </Panel>
      </div>

      <div className="min-h-0 flex-1 overflow-auto p-3">
        {verdict ? (
          <div className="flex h-full min-h-0 flex-col gap-2">
            {analysis && <ComplianceRollup compliance={analysis.compliance} />}
            {analysis && (
              <DevicePanel
                devices={analysis.devices}
                nonCompliant={analysis.compliance.nonCompliantDevices}
                selected={device}
                onSelect={(key) => {
                  setDevice(key)
                  // Explicit because the open message is owned here: the remount key below only resets state
                  // inside the component it keys.
                  setOpenIndex(null)
                }}
              />
            )}
            {selected && <TimingPanel device={selected} onOpenMessage={setOpenIndex} />}
            <div className="min-h-0 flex-1">
              {/* Still keyed by source and device — it no longer resets the open message, which is owned above,
                  but it does discard the fetched message body so a stale one cannot flash into the new panel. */}
              <MessageSetResult
                key={`${verdict.templateId}:${device ?? 'all'}`}
                sourceId={verdict.templateId}
                messageCount={verdict.messageCount}
                results={findings ?? []}
                indices={indices}
                version={standard.version}
                targetWarnings={verdict.targetWarnings}
                openIndex={openIndex}
                onOpenIndex={setOpenIndex}
              />
            </div>
          </div>
        ) : (
          <p className="text-sm text-muted">{t('pickASource')}</p>
        )}
      </div>
    </div>
  )
}
