import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useWorkspace, type WorkspaceProps } from '../workspace/workspaceContext.js'
import { Api } from '../api/http.js'
import {
  onMessagesSent,
  onStreamComplete,
  onStreamError,
  onStreamListening,
} from '../api/signalr.js'
import TransportConfigForm from '../shared/TransportConfigForm.jsx'
import EditConnectionPanel from '../shared/EditConnectionPanel.jsx'
import { defaultTransport, type TransportOptions } from '../shared/transportDefaults.js'
import {
  useSettings,
  DEFAULT_HL7_STANDARD,
  type Hl7StandardSetting,
} from '../settings/settingsContext.js'
import SourceLibraryPanel from '../shared/SourceLibraryPanel.jsx'
import TargetWarnings from '../shared/TargetWarnings.jsx'
import AppTargetNote from '../shared/AppTargetNote.jsx'
import StartStopAllBar from '../shared/StartStopAllBar.jsx'
import LiveStreamView from './LiveStreamView.jsx'
import {
  Panel,
  Button,
  Input,
  NumberInput,
  Select,
  Field,
  Checkbox,
  CollapsiblePanel,
} from '../shared/ui/index.js'
import { reportError } from '../shared/reportError.js'
import { useFailureReasonText, useFailureText } from '../shared/failureText.js'
import { useWorkspaceControl } from '../shared/useWorkspaceControl.js'
import { useLiveInstanceList } from '../shared/useLiveInstanceList.js'
import { useInstanceStatusText } from '../shared/instanceStatus.js'
import { canStopStream, primaryStreamAction, type PrimaryStreamAction } from './streamActions.js'

type Source = Awaited<ReturnType<typeof Api.listTemplates>>[number]
type Stream = Awaited<ReturnType<typeof Api.listStreams>>[number]
type ReplayOptions = Parameters<typeof Api.scheduleStream>[1]
type Created = Awaited<ReturnType<typeof Api.createStream>>
type SubstitutionWarning = Created['substitutionWarnings'][number]
type TargetWarning = Created['targetWarnings'][number]

export default function SimulatorWorkspace({ initialSourceId }: WorkspaceProps) {
  const { workspaceId } = useWorkspace()
  const { get } = useSettings()
  const { t } = useTranslation('simulator')
  const failureText = useFailureText()
  const failureReasonText = useFailureReasonText()
  const statusText = useInstanceStatusText()
  const [source, setSource] = useState<Source | null>(null)
  const [name, setName] = useState('stream')
  const [subPath, setSubPath] = useState('')
  const [subValue, setSubValue] = useState('')
  // On by default, mirroring the Receiver's validate-on-receive checkbox. Off is the setting that makes a
  // stream report nothing wrong because nothing was looking, so it is the one the operator has to choose.
  const [validateAcks, setValidateAcks] = useState(true)
  // Off by default, so replay stays byte-for-byte what the source held. On, every send carries a new MSH-10 —
  // what a receiver that discards a control id it has already seen needs, or it keeps the first send and quietly
  // drops every loop after it.
  const [freshControlIds, setFreshControlIds] = useState(false)
  // Seed from the configured connection default (settings); fall back to the form's blank value.
  const [transport, setTransport] = useState<TransportOptions>(() => ({
    ...defaultTransport,
    ...(get('hl7.simulator.connection', {}) as Partial<TransportOptions>),
  }))
  const [replay, setReplay] = useState<ReplayOptions>({
    mode: 'TimestampDelta',
    speedMultiplier: 1,
    fixedRateHz: 1,
    loopCount: 0,
    gapCapMs: null,
  })
  const [error, setError] = useState<string | null>(null)
  // Both warning channels the create-stream response carries, and neither of which reached the screen before.
  // A substitution that silently did nothing is indistinguishable from one that worked, and a target that was
  // not fully applied is indistinguishable from one that was.
  const [substitutionWarnings, setSubstitutionWarnings] = useState<SubstitutionWarning[]>([])
  const [targetWarnings, setTargetWarnings] = useState<TargetWarning[]>([])
  // Inline connection editor: which stream (if any) is being edited, and its working transport copy.
  const [editingId, setEditingId] = useState<string | null>(null)
  const [editTransport, setEditTransport] = useState<TransportOptions>(defaultTransport)

  // `activeStreamId` is the stream whose feed is shown (single-stream view).
  const {
    items: streams,
    refresh,
    activeId: activeStreamId,
    select: selectStream,
  } = useLiveInstanceList(workspaceId, {
    list: Api.listStreams,
    idOf: (s) => s.streamId,
    // The simulator has no per-progress SignalR event, so the stream list's live status + loop counter would
    // otherwise freeze the moment a stream runs. Re-fetch on sent-message activity (debounced) and at
    // completion/error so those indicators track a running stream.
    subscribe: (ws, { refresh, scheduleRefresh }) => [
      onMessagesSent(ws, scheduleRefresh),
      onStreamComplete(ws, refresh),
      onStreamError(ws, refresh),
      // A Server-role stream announces its port and then waits for a peer; nothing else fires meanwhile.
      onStreamListening(ws, refresh),
    ],
  })

  /**
   * Run a stream control, refresh the list, and put any failure in the panel's error line.
   *
   * Never a bare `Api.x(id).then(refresh)`: with no catch, a start that failed — a port already in use, say —
   * looks exactly like one that worked: no error, and a list that simply does not change.
   */
  const control = useWorkspaceControl(refresh, setError, String(t('error')))

  const selectSource = (next: Source | null) => {
    setSource(next)
    // Errors are only raised on submit, so a stale one (e.g. "pick a source first") would sit there after the
    // user has already fixed it. Choosing a source invalidates the previous attempt's complaint.
    setError(null)
    // A single-message source has no inter-message timing, so TimestampDelta can't schedule it — default such
    // sources to Fixed Rate on selection so the stream is valid without the user having to switch modes.
    if (next?.messageCount === 1) {
      setReplay((r) => ({ ...r, mode: 'FixedRate' }))
    }
  }

  const createStream = async () => {
    setError(null)
    // Cleared before the attempt, not only on success: warnings left from the previous create would sit beside
    // this one's error and read as statements about it.
    setSubstitutionWarnings([])
    setTargetWarnings([])
    if (!source) {
      setError(t('pickSourceFirst'))
      return
    }
    const substitutions = subPath ? [{ path: subPath, value: subValue }] : []
    // A stream is only kept if it survives connect + schedule validation; on a blocking error (or a thrown
    // failure) we roll back the just-created stream so an invalid one never lingers in the list.
    let createdId: string | null = null
    try {
      const res = await Api.createStream({
        workspaceId,
        templateId: source.templateId,
        name,
        substitutions,
        validateAcks,
        freshControlIds,
        // Acknowledgements are checked against the same app-wide conformance target as everything else
        // (Settings → HL7 → General), so a stream and the receiver answering it judge by one standard.
        standard: get('hl7.standard', DEFAULT_HL7_STANDARD) as Hl7StandardSetting,
      })
      createdId = res.descriptor.streamId
      setSubstitutionWarnings(res.substitutionWarnings)
      setTargetWarnings(res.targetWarnings)
      await Api.connectStream(createdId, transport)
      const schedule = await Api.scheduleStream(createdId, replay)
      if (schedule.warnings?.some((w) => w.severity === 'Error')) {
        await Api.deleteStream(createdId)
        setError(
          t('scheduleBlockingWarnings', {
            warnings: schedule.warnings.map((w) => w.message).join('; '),
          }),
        )
        return
      }
      void refresh()
    } catch (e) {
      if (createdId) {
        // Reported, not swallowed: the error line below carries the *original* failure, so a rollback that
        // also fails has nowhere user-visible to go — and it leaves a stream alive on the backend that the UI
        // has already forgotten about. Console is a poor home for it, but it beats no home.
        await Api.deleteStream(createdId).catch((err: unknown) =>
          reportError('rolling back a half-created stream failed', err),
        )
      }
      setError(failureText(e, String(t('error'))))
    }
  }

  // A stream is "active" while Running, Paused, or Listening. Shared by the Start/Stop All bar and the config
  // panel's default collapse — the new-stream form folds away once a run is underway.
  // Listening counts: a Server-role stream that has bound is holding a port and waiting for a peer, so it needs
  // stopping like any other live stream, and reconfiguring it under that binding is exactly what the disabled
  // control prevents.
  const isStreamActive = (s: Stream) =>
    s.status === 'Running' || s.status === 'Paused' || s.status === 'Listening'

  return (
    <div className="flex h-full">
      <div className="w-80 p-3 space-y-3 overflow-auto border-r border-edge">
        {/* Folds away while an edit is open too, so the library appears once rather than twice — the edit block
            has its own. `defaultCollapsed` is a default, so a user who deliberately expanded this keeps it. */}
        <CollapsiblePanel
          title={t('newStream')}
          defaultCollapsed={streams.some(isStreamActive) || editingId !== null}
        >
          {/* First, because picking a source is the first step of configuring a stream rather than a fixture of
              the tab. It folds away with the form once a stream is active, which is the point. */}
          {/* Only the new-stream panel auto-selects: the repoint panel below belongs to an existing stream, and
              silently changing that stream's source because the tab was opened from Landing would be a real
              edit nobody asked for. */}
          <SourceLibraryPanel
            selectedId={source?.templateId}
            autoSelectId={initialSourceId}
            onSelect={selectSource}
          />
          <Field label={t('streamName')} className="text-sm">
            <Input value={name} onChange={(e) => setName(e.target.value)} className="w-full" />
          </Field>
          {/* Visible labels, not placeholders alone: `PV1.3` / `ROOM_B` are examples of what goes in, and on
              their own they leave a sighted user guessing what the two boxes are for. */}
          <div className="grid grid-cols-2 gap-2 text-sm">
            <Field label={t('subPath')}>
              <Input
                placeholder="PV1.3"
                value={subPath}
                onChange={(e) => setSubPath(e.target.value)}
              />
            </Field>
            <Field label={t('subValue')}>
              <Input
                placeholder="ROOM_B"
                value={subValue}
                onChange={(e) => setSubValue(e.target.value)}
              />
            </Field>
          </div>
          <TransportConfigForm value={transport} onChange={setTransport} />
          <div className="grid grid-cols-2 gap-2 text-sm">
            {/* The full row: at half this sidebar's width the longer mode's name is cut off. */}
            <Field label={t('timing')} className="col-span-2">
              <Select
                value={replay.mode}
                onChange={(e) =>
                  setReplay({ ...replay, mode: e.target.value as ReplayOptions['mode'] })
                }
              >
                <option value="TimestampDelta">{t('modes.TimestampDelta')}</option>
                <option value="FixedRate">{t('modes.FixedRate')}</option>
              </Select>
            </Field>
            {/* Only where it means something: Timestamp Delta takes its cadence from the messages, so a rate
                field there would be an input with no effect. The value is kept while hidden, so switching back
                and forth does not lose it. */}
            {replay.mode === 'FixedRate' && (
              <Field label={t('rateHz')}>
                <NumberInput
                  min="0"
                  step="any"
                  value={replay.fixedRateHz ?? 1}
                  onValueChange={(n) => setReplay({ ...replay, fixedRateHz: n })}
                />
              </Field>
            )}
            <Field label={t('speed')}>
              <NumberInput
                min="0"
                step="any"
                value={replay.speedMultiplier ?? 1}
                onValueChange={(n) => setReplay({ ...replay, speedMultiplier: n })}
              />
            </Field>
            <Field label={t('loops')}>
              <NumberInput
                min="0"
                step="1"
                value={replay.loopCount ?? 0}
                onValueChange={(n) => setReplay({ ...replay, loopCount: Math.trunc(n) })}
              />
            </Field>
          </div>
          <Checkbox
            className="text-sm"
            label={t('validateAcks')}
            checked={validateAcks}
            onChange={(e) => setValidateAcks(e.target.checked)}
          />
          {validateAcks && <AppTargetNote what="acks" />}
          <Checkbox
            className="text-sm"
            label={t('freshControlIds')}
            checked={freshControlIds}
            onChange={(e) => setFreshControlIds(e.target.checked)}
          />
          {/* createStream handles its own failures into `error`, so the promise is deliberately dropped here. It
              creates the stream ready to start and no further: Start is its own step so several streams can be
              staged and released together by Start All, on one timeline. */}
          <Button className="w-full" onClick={() => void createStream()}>
            {t('createStream')}
          </Button>
          {error && <div className="text-xs text-err">{String(error)}</div>}
          {/* Listed per message rather than collapsed by path, which is the opposite of what the Generator
              does and deliberately so: a generated set is uniform, so one missed path missed every message,
              while these messages come from a file and genuinely differ — knowing *which* ones the
              substitution skipped is the whole information. */}
          {substitutionWarnings.length > 0 && (
            <div className="text-xs text-warn" data-testid="substitution-warnings">
              <div>{t('substitutionsNotApplied')}</div>
              {/* The detail already names the message the substitution missed, so the row does not number it
                  again — doing so printed two different indices for one row, because the backend counts
                  messages from zero and a label meant for a person would not. */}
              <ul className="list-inside list-disc">
                {substitutionWarnings.map((w) => (
                  <li key={`${w.path}:${w.messageIndex}`}>
                    {t('substitutionSkipped', { path: w.path, detail: w.detail })}
                  </li>
                ))}
              </ul>
            </div>
          )}
          <TargetWarnings warnings={targetWarnings} />
        </CollapsiblePanel>

        <StartStopAllBar
          count={streams.length}
          onStartAll={() => control(() => Api.startAllStreams(workspaceId))}
          onStopAll={() => control(() => Api.stopAllStreams(workspaceId))}
        />

        <div className="space-y-1">
          {streams.map((s) => (
            <Panel
              key={s.streamId}
              className={`p-2 text-xs transition-colors ${
                s.streamId === activeStreamId
                  ? 'border-accent bg-surface-selected ring-1 ring-accent'
                  : 'hover:bg-surface2'
              }`}
            >
              <button
                type="button"
                aria-pressed={s.streamId === activeStreamId}
                onClick={() => selectStream(s.streamId)}
                className="flex w-full items-center justify-between text-left"
              >
                <span>
                  {s.name} <span className="text-muted">[{statusText(s.status)}]</span>
                </span>
                <span className="text-muted">×{s.loopNumber}</span>
              </button>
              {s.boundPort != null && (
                // A Server-role stream waits here for a peer to dial in, so this is the operator's only way to
                // learn where — especially when the port was configured as 0 and the OS chose it.
                <div className="text-muted">{t('streams.listeningOn', { port: s.boundPort })}</div>
              )}
              {s.failure && (
                // Why it last failed, from the listing rather than the StreamError event, so it survives a refresh
                // — the way a receiver's row shows its own. A failed dial leaves the stream Stopped, so without
                // this the row reads as though the operator stopped it. Named failures are the catalogue's
                // sentence; the operating system's own text is shown as written.
                <div className="text-muted">{failureReasonText(s.failure)}</div>
              )}
              <div className="flex gap-1 mt-1">
                {/* Words, and only the actions the state allows. Glyphs are not enough here: Start and Resume
                    are near-identical triangles, and some system fonts draw Pause as a square beside Stop's
                    square — so the rules for which action applies live in streamActions.ts. */}
                <PrimaryStreamButton
                  action={primaryStreamAction(s.status)}
                  onAction={(action) =>
                    control(() =>
                      action === 'pause'
                        ? Api.pauseStream(s.streamId)
                        : action === 'resume'
                          ? Api.resumeStream(s.streamId)
                          : Api.startStream(s.streamId),
                    )
                  }
                />
                <Button
                  variant="secondary"
                  size="sm"
                  disabled={!canStopStream(s.status)}
                  onClick={() => control(() => Api.stopStream(s.streamId))}
                >
                  {t('controls.stop')}
                </Button>
                <Button
                  variant="secondary"
                  size="sm"
                  title={t('controls.edit')}
                  aria-label={t('controls.edit')}
                  // Changing the connection of a running/paused stream only takes effect on restart, so gate it.
                  disabled={isStreamActive(s)}
                  onClick={() => {
                    setEditingId(s.streamId)
                    setEditTransport((s.transport ?? defaultTransport) as TransportOptions)
                  }}
                >
                  ✎
                </Button>
                <Button
                  variant="secondary"
                  size="sm"
                  title={t('controls.delete')}
                  aria-label={t('controls.delete')}
                  onClick={() => control(() => Api.deleteStream(s.streamId))}
                >
                  🗑
                </Button>
              </div>

              {editingId === s.streamId && (
                <>
                  {/* The same panel the new-stream form uses, at this call site rather than inside
                      EditConnectionPanel — that one is shared with the Receiver, which has no source. Changing
                      the source re-applies substitutions and rebuilds the schedule server-side, so it takes
                      effect immediately rather than waiting for Save. */}
                  <div className="mt-1 space-y-1">
                    <div className="text-muted">{t('changeSource')}</div>
                    <SourceLibraryPanel
                      selectedId={s.templateId ?? undefined}
                      onSelect={(next) =>
                        control(() =>
                          // Substitutions are not carried over: they are paths into the old source, and one
                          // that does not resolve in the new one would report warnings about a choice the
                          // operator never made.
                          Api.changeStreamSource(s.streamId, {
                            templateId: next.templateId,
                            substitutions: null,
                          }),
                        )
                      }
                    />
                  </div>
                  <EditConnectionPanel
                    value={editTransport}
                    onChange={setEditTransport}
                    onCancel={() => setEditingId(null)}
                    onSave={() =>
                      control(async () => {
                        await Api.connectStream(s.streamId, editTransport)
                        setEditingId(null)
                      })
                    }
                  />
                </>
              )}
            </Panel>
          ))}
        </div>
      </div>

      <LiveStreamView
        workspaceId={workspaceId}
        streamId={activeStreamId}
        streams={streams}
        noneYet={streams.length === 0 ? t('noneYet') : null}
      />
    </div>
  )
}

/**
 * The stream card's one state-following lifecycle button: Start, Pause or Resume, whichever applies now.
 *
 * `null` renders Start disabled rather than nothing, so the row keeps its shape and the reason is legible: the
 * stream is started, and waiting on something that is not this button.
 */
function PrimaryStreamButton({
  action,
  onAction,
}: {
  action: PrimaryStreamAction
  onAction: (action: Exclude<PrimaryStreamAction, null>) => void
}) {
  const { t } = useTranslation('simulator')
  // i18n-keys: controls.start controls.pause controls.resume
  const label = t(`controls.${action ?? 'start'}`)
  return (
    <Button
      variant="secondary"
      size="sm"
      disabled={action === null}
      onClick={() => action && onAction(action)}
    >
      {label}
    </Button>
  )
}
