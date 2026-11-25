import { useEffect, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Api } from '../api/http.js'
import { useSettings, type Hl7Version } from '../settings/settingsContext.js'
import ValidationPanel from './ValidationPanel.jsx'
import MessageViewer from './MessageViewer.jsx'
import TargetWarnings from './TargetWarnings.jsx'
import { messageNumber } from './messageNumber.js'
import { Alert, ListButton, Panel } from './ui/index.js'
import { useFailureText } from './failureText.js'
import type { components } from '../api/schema'

type ValidationResult = components['schemas']['ValidationResult']
type TargetWarning = components['schemas']['TargetWarning']
type Message = components['schemas']['MessageDetail']

/**
 * How many index buttons the strip offers.
 *
 * A generated set is whatever count the operator asked for, so an uncapped strip is one DOM node per message —
 * thousands of them, for a control nobody scrolls that far through. Anything past the cap is still reachable: a
 * finding's index is itself the link to its message, which is the only reason to want a specific one.
 */
const INDEX_STRIP_CAP = 100

/**
 * A checked message set: how many messages, what the validator found, and any one of them opened for inspection.
 *
 * The half the Generator and the Validator have in common: they differ in how a set *arrives* and not at all in
 * what happens next, so the pair shares one implementation rather than two that drift.
 *
 * `version` is the *checked* target's version, not the app-wide setting — the field dictionary captioning the
 * viewer must describe the standard the verdict was reached under, which for a per-run override is not the one
 * in Settings.
 *
 * Give it a `key` of the source id. There is deliberately no effect resetting the open message when the set
 * changes — remounting is React's own answer to "this is about something else now", and it cannot leave one
 * piece of state behind the way a hand-written reset can. The Validator extends that key with the selected
 * device for the same reason.
 *
 * `indices` narrows the strip to a subset — how the Validator scopes it to one device's messages. They are
 * **absolute positions in the source**, not a renumbering: that is what the message endpoint takes and what a
 * finding names, and renumbering them here would reintroduce in the UI the position-versus-identity confusion
 * `SourceMessageIndexTests` pins on the backend. Omitted means the whole set, which is what the Generator passes.
 *
 * `targetWarnings` is what the backend could not honour about the target this verdict was reached under. It
 * renders here, above the findings, because it qualifies the whole verdict rather than any message in it — and
 * here rather than in each tab so neither can forget it. The Validator issues two calls that both carry the
 * list; it passes the verdict's copy, and the analysis response's identical one goes unrendered.
 *
 * Which message is open is **optionally controlled**: pass `openIndex`/`onOpenIndex` and the owner decides, which
 * is how the Validator's timing panel opens the message before an outlier gap from a control that sits above this
 * component. Pass neither — as the Generator does — and it keeps its own state, unchanged. What it must never do
 * is both: a controlled instance that also moved itself would show one message while its owner believed another.
 */
export default function MessageSetResult({
  sourceId,
  messageCount,
  results,
  version,
  indices,
  targetWarnings,
  openIndex: controlledOpenIndex,
  onOpenIndex,
}: {
  sourceId: string
  messageCount: number
  results: ValidationResult[]
  version: Hl7Version
  indices?: number[]
  targetWarnings?: readonly TargetWarning[]
  openIndex?: number | null
  onOpenIndex?: (index: number | null) => void
}) {
  const { t } = useTranslation('validation')
  const { fieldPathNotation } = useSettings()
  const [ownOpenIndex, setOwnOpenIndex] = useState<number | null>(null)
  const isControlled = controlledOpenIndex !== undefined
  const openIndex = isControlled ? controlledOpenIndex : ownOpenIndex

  // Which segment the viewer should reveal, when the operator arrived by clicking a finding's path rather than a
  // message index. Cleared by every other way of changing which message is open — following a finding is the only
  // thing that names a segment, so anything else must not inherit the last one's.
  const [focus, setFocus] = useState<{ segment: string; occurrence: number } | null>(null)

  const setOpenIndex = (index: number | null) => {
    setFocus(null)
    if (isControlled) {
      onOpenIndex?.(index)
      return
    }
    setOwnOpenIndex(index)
  }

  const openFinding = (result: ValidationResult) => {
    if (isControlled) {
      onOpenIndex?.(result.messageIndex)
    } else {
      setOwnOpenIndex(result.messageIndex)
    }
    // Guarded by the panel, which only offers the control where an occurrence exists; narrowed again here so the
    // viewer's contract stays "a real target or none" rather than one it has to defend.
    setFocus(
      result.segmentOccurrence == null
        ? null
        : { segment: result.segment, occurrence: result.segmentOccurrence },
    )
  }

  // Carries the index it was fetched for, so the viewer can be rendered from a match rather than from a second
  // piece of state kept in step with the first. Clearing it on a new request would mean writing state
  // synchronously in an effect, which is the cascade the lint rule exists to stop.
  const [loaded, setLoaded] = useState<{ index: number; message: Message } | null>(null)
  // Why the open message would not load, keyed by index the same way. The choice stays made and the reason takes
  // the viewer's place: clearing the choice instead would make a failed click look ignored.
  const [failed, setFailed] = useState<{ index: number; text: string } | null>(null)
  const failureText = useFailureText()
  // Held in a ref so the fetch effect can compose the sentence without taking the hook's callback as a
  // dependency, which would re-fetch whenever the language changed.
  const failureTextRef = useRef(failureText)
  useEffect(() => {
    failureTextRef.current = failureText
  }, [failureText])

  useEffect(() => {
    if (openIndex === null) return
    let live = true
    Api.templateMessage(sourceId, openIndex)
      .then((message) => {
        if (live) setLoaded({ index: openIndex, message })
      })
      .catch((e: unknown) => {
        if (live) setFailed({ index: openIndex, text: failureTextRef.current(e, t('openFailed')) })
      })
    return () => {
      live = false
    }
  }, [sourceId, openIndex, t])

  const message = loaded && loaded.index === openIndex ? loaded.message : null
  const failure = !message && failed && failed.index === openIndex ? failed.text : null
  const offered = indices ?? Array.from({ length: messageCount }, (_, i) => i)
  const shown = Math.min(offered.length, INDEX_STRIP_CAP)

  return (
    <div className="flex h-full min-h-0 flex-col gap-2">
      <TargetWarnings warnings={targetWarnings ?? []} />
      <div className="text-xs text-muted">{t('checked', { count: offered.length })}</div>
      <ValidationPanel
        results={results}
        notation={fieldPathNotation}
        onSelectMessage={setOpenIndex}
        onSelectFinding={openFinding}
      />
      <Panel className="p-2">
        <div className="mb-1 text-xs text-muted">
          {shown < offered.length
            ? t('openMessageCapped', { shown, count: offered.length })
            : t('openMessage')}
        </div>
        <div className="flex max-h-20 flex-wrap gap-1 overflow-auto">
          {offered.slice(0, shown).map((index) => (
            <ListButton
              key={index}
              variant="chip"
              selected={openIndex === index}
              data-testid={`open-message-${index}`}
              onClick={() => setOpenIndex(index)}
            >
              #{messageNumber(index)}
            </ListButton>
          ))}
        </div>
      </Panel>
      {message && (
        <div className="min-h-0 flex-1">
          <MessageViewer
            message={message}
            notation={fieldPathNotation}
            version={version}
            focus={focus}
            onClose={() => setOpenIndex(null)}
          />
        </div>
      )}
      {failure && (
        <Alert
          title={t('openFailedTitle')}
          onDismiss={() => setOpenIndex(null)}
          dismissLabel={t('dismiss')}
        >
          {failure}
        </Alert>
      )}
    </div>
  )
}
