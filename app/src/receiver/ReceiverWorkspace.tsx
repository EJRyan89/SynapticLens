import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useWorkspace } from '../workspace/workspaceContext.js'
import { Api } from '../api/http.js'
import { onReceiverStatus, onMessagesReceived } from '../api/signalr.js'
import TransportConfigForm from '../shared/TransportConfigForm.jsx'
import EditConnectionPanel from '../shared/EditConnectionPanel.jsx'
import { defaultTransport, type TransportOptions } from '../shared/transportDefaults.js'
import { receiverLabel } from '../shared/transportLabels.js'
import TargetWarnings from '../shared/TargetWarnings.jsx'
import { type TargetWarning } from '../shared/targetWarningText.js'
import {
  useSettings,
  DEFAULT_HL7_STANDARD,
  type Hl7StandardSetting,
} from '../settings/settingsContext.js'
import ReceivedStreamView from './ReceivedStreamView.jsx'
import StartStopAllBar from '../shared/StartStopAllBar.jsx'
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
import { useWorkspaceControl } from '../shared/useWorkspaceControl.js'
import { useLiveInstanceList } from '../shared/useLiveInstanceList.js'
import { useFailureReasonText } from '../shared/failureText.js'
import { useInstanceStatusText } from '../shared/instanceStatus.js'
import AppTargetNote from '../shared/AppTargetNote.jsx'
import { listenDescription } from '../shared/listenDescription.js'

type Receiver = Awaited<ReturnType<typeof Api.listReceivers>>[number]
type ReceiverOptions = Parameters<typeof Api.startReceiver>[1]

export default function ReceiverWorkspace() {
  const { workspaceId } = useWorkspace()
  const { get } = useSettings()
  const { t } = useTranslation('receiver')
  const failureReasonText = useFailureReasonText()
  const statusText = useInstanceStatusText()
  // Seed from the configured receiver connection default (settings); fall back to a Server listener.
  const [transport, setTransport] = useState<TransportOptions>(() => ({
    ...defaultTransport,
    role: 'Server',
    host: '',
    port: 8000,
    ...(get('hl7.receiver.connection', {}) as Partial<TransportOptions>),
  }))
  const [filePath, setFilePath] = useState('')
  const canPickFile = typeof window !== 'undefined' && !!window.synapticLens?.pickSaveFile
  // A Save dialog rather than an Open one: the capture is a file this receiver is about to write, and it may
  // not exist yet. Starts from whatever is typed, so Browse refines a path rather than replacing it blind.
  const browseCapture = async () => {
    const chosen = await window.synapticLens?.pickSaveFile(filePath || undefined)
    if (chosen) setFilePath(chosen)
  }
  // Rotation is off unless a size is given, so null — an empty box — means "one unbounded file", which is what
  // a capture has always been.
  const [maxFileKb, setMaxFileKb] = useState<number | null>(null)
  const [maxFiles, setMaxFiles] = useState<number | null>(null)
  const [whenFull, setWhenFull] = useState<'DropOldest' | 'StopCapturing'>('DropOldest')
  const [validate, setValidate] = useState(true)
  const [notice, setNotice] = useState<string | null>(null)
  // What the last action here could not honour about the conformance target — starting a receiver, or promoting
  // its capture. Both read the same app-wide setting and both are worth qualifying: the receiver checks every
  // arrival against it for as long as it runs, and the promotion's findings become the library's error counts.
  // Kept apart from `notice` rather than folded into it because the notice is one composed string while these
  // are structured facts the shared component renders — and because starting a receiver raises no notice at all.
  const [targetWarnings, setTargetWarnings] = useState<TargetWarning[]>([])
  // Inline connection editor: which receiver (if any) is being edited, and its working transport copy.
  const [editingId, setEditingId] = useState<string | null>(null)
  const [editTransport, setEditTransport] = useState<TransportOptions>(defaultTransport)
  const [error, setError] = useState<string | null>(null)

  // `activeReceiverId` is the receiver whose feed is shown (single-connection view).
  const {
    items: receivers,
    refresh,
    activeId: activeReceiverId,
    select: selectReceiver,
  } = useLiveInstanceList(workspaceId, {
    list: Api.listReceivers,
    idOf: (r) => r.receiverId,
    // `ReceiverStatus` only fires on connection state changes, so the per-receiver message counter would
    // freeze between them while traffic flows. Re-fetch on received-message activity too, debounced so a busy
    // feed doesn't hammer the API.
    subscribe: (ws, { refresh, scheduleRefresh }) => [
      onReceiverStatus(ws, refresh),
      onMessagesReceived(ws, scheduleRefresh),
    ],
  })

  /**
   * Run a receiver control, refresh the list, and surface any failure.
   *
   * Mirrors the simulator's helper and closes a parity gap: this workspace had no error state at all, so any
   * rejected call — the API unreachable, a promote that fails — was swallowed entirely.
   *
   * Note what this is *not* for: a receiver that cannot bind still returns 200, carrying `status: "Error"` and a
   * detail, and the list already shows that per row. So the failure this catches is the request itself failing,
   * not the receiver failing to start.
   */
  const control = useWorkspaceControl(refresh, setError, String(t('error')))

  const start = async () => {
    const options: ReceiverOptions = {
      transport,
      validateOnReceive: validate,
      sinks: {
        filePath: filePath || null,
        fileFormat: 'NewlineDelimited',
        rotation: {
          // kB in the form because a byte count is not a number anybody wants to type, rounded because the
          // contract counts whole bytes. Empty stays null, which is what leaves rotation off rather than setting
          // it to zero.
          maxFileBytes: maxFileKb === null ? null : Math.round(maxFileKb * 1024),
          maxFiles,
          whenFull,
        },
      },
      // The receiver validates against the app-wide conformance target chosen in Settings (HL7 → General).
      standard: get('hl7.standard', DEFAULT_HL7_STANDARD) as ReceiverOptions['standard'],
    }
    const started = await Api.startReceiver(workspaceId, options)
    // The receiver checks every message that arrives against this target for as long as it runs, so a part of
    // it that could not be applied is worth saying once, here, where the choice was just made.
    setTargetWarnings(started.targetWarnings)
    // No refresh here: every caller goes through `control`, which refreshes once the op resolves. Refreshing
    // in both places listed the receivers twice per start.
  }

  // Promotes this receiver's capture into the shared source library, where the Simulator can replay it. The
  // promoted messages are validated under the same conformance profile the rest of the app uses.
  const promote = async (id: string) => {
    const standard = get('hl7.standard', DEFAULT_HL7_STANDARD) as Hl7StandardSetting
    const res = await Api.promoteCapture(id, standard)
    setNotice(t('promoted', { count: Number(res.messageCount), id: res.sourceId.slice(0, 8) }))
    setTargetWarnings(res.targetWarnings)
  }

  // A receiver is "active" while Listening or Connected. Shared by the Start/Stop All bar and the
  // config panel's default collapse — the new-receiver form folds away once a receiver is live.
  const isReceiverActive = (r: Receiver) => r.status === 'Listening' || r.status === 'Connected'
  // Where the form, as it stands, would listen — said in the pane before the first receiver exists.
  const listen = listenDescription(transport)

  return (
    <div className="flex h-full">
      <div className="w-80 p-3 space-y-3 overflow-auto border-r border-edge">
        <CollapsiblePanel
          title={t('newReceiver')}
          defaultCollapsed={receivers.some(isReceiverActive)}
        >
          <TransportConfigForm value={transport} onChange={setTransport} />
          <Field label={t('captureFile')} className="text-sm">
            <div className="flex gap-2">
              <Input
                placeholder={t('captureFilePlaceholder')}
                value={filePath}
                onChange={(e) => setFilePath(e.target.value)}
                spellCheck={false}
                className="min-w-0 flex-1 font-mono text-xs"
              />
              {/* Desktop only: a browser has no native dialog to offer, and the field still takes a typed path. */}
              {canPickFile && (
                <Button variant="secondary" size="sm" onClick={() => void browseCapture()}>
                  {t('browse')}
                </Button>
              )}
            </div>
          </Field>
          {/* Only with a capture path set: rotation limits mean nothing without one, and rendering them
              unconditionally would put three dead controls in front of every receiver that captures nothing. */}
          {filePath && (
            <div className="grid grid-cols-2 gap-2 text-sm">
              <Field label={t('rotation.maxFileKb')}>
                <NumberInput
                  optional
                  min="0"
                  step="any"
                  placeholder={t('rotation.unlimited')}
                  value={maxFileKb}
                  onValueChange={setMaxFileKb}
                />
              </Field>
              <Field label={t('rotation.maxFiles')}>
                <NumberInput
                  optional
                  min="0"
                  step="1"
                  placeholder={t('rotation.unlimited')}
                  value={maxFiles}
                  onValueChange={(n) => setMaxFiles(n === null ? null : Math.trunc(n))}
                />
              </Field>
              <div className="col-span-2">
                <Field label={t('rotation.whenFull')}>
                  <Select
                    value={whenFull}
                    onChange={(e) => setWhenFull(e.target.value as typeof whenFull)}
                  >
                    <option value="DropOldest">{t('rotation.dropOldest')}</option>
                    <option value="StopCapturing">{t('rotation.stopCapturing')}</option>
                  </Select>
                </Field>
              </div>
            </div>
          )}
          <Checkbox
            className="text-sm"
            label={t('validateOnReceive')}
            checked={validate}
            onChange={(e) => setValidate(e.target.checked)}
          />
          {validate && <AppTargetNote what="received" />}
          <Button className="w-full" onClick={() => control(start)}>
            {t('startReceiver')}
          </Button>
          {/* Mirrors the simulator's error line, so a failure here has somewhere to go. */}
          {error && <div className="text-xs text-err">{error}</div>}
        </CollapsiblePanel>

        <StartStopAllBar
          count={receivers.length}
          onStartAll={() => control(() => Api.startAllReceivers(workspaceId))}
          onStopAll={() => control(() => Api.stopAllReceivers(workspaceId))}
        />

        {/* Rendered when either half has something to say: promoting raises a notice, starting a receiver
            raises none, and the shortfall is worth showing in both cases. */}
        {(notice || targetWarnings.length > 0) && (
          <Panel className="p-2 text-xs text-ok">
            {notice}
            <TargetWarnings warnings={targetWarnings} />
          </Panel>
        )}

        <div className="space-y-1">
          {receivers.map((r) => (
            <Panel
              key={r.receiverId}
              className={`p-2 text-xs space-y-1 transition-colors ${
                r.receiverId === activeReceiverId
                  ? 'border-accent bg-surface-selected ring-1 ring-accent'
                  : 'hover:bg-surface2'
              }`}
            >
              <button
                type="button"
                aria-pressed={r.receiverId === activeReceiverId}
                onClick={() => selectReceiver(r.receiverId)}
                className="block w-full text-left"
              >
                {receiverLabel(r)} <span className="text-muted">[{statusText(r.status)}]</span>
              </button>
              <div className="text-muted">
                {t('stats', { messages: r.messagesReceived, connections: r.activeConnections })}
                {r.failure ? ` · ${failureReasonText(r.failure)}` : ''}
              </div>
              {/* Only once it has stopped. A capture that is working needs no announcement, and a badge that is
                  always present is one the eye stops reading — which costs exactly the case it exists for. */}
              {r.capture === 'Full' && <div className="text-warn">{t('captureFull')}</div>}
              {/* The reason is the row's failure, on the line above; this says what it cost. */}
              {r.capture === 'Failed' && <div className="text-err">{t('captureFailed')}</div>}
              <div className="flex gap-1">
                {/* One button that reads Start or Stop by state, as a stream card's does: a receiver has no
                    pause, so its whole lifecycle is this toggle. */}
                {isReceiverActive(r) ? (
                  <Button
                    variant="secondary"
                    size="sm"
                    onClick={() => control(() => Api.stopReceiver(r.receiverId))}
                  >
                    {t('controls.stop')}
                  </Button>
                ) : (
                  <Button
                    variant="secondary"
                    size="sm"
                    onClick={() => control(() => Api.startReceiverById(r.receiverId))}
                  >
                    {t('controls.start')}
                  </Button>
                )}
                <Button
                  variant="secondary"
                  size="sm"
                  title={t('controls.edit')}
                  aria-label={t('controls.edit')}
                  // Editing the connection while listening would rebind the socket, so only when stopped.
                  disabled={isReceiverActive(r)}
                  onClick={() => {
                    setEditingId(r.receiverId)
                    setEditTransport(r.transport as TransportOptions)
                  }}
                >
                  ✎
                </Button>
                <Button
                  variant="secondary"
                  size="sm"
                  title={t('saveAsSource')}
                  onClick={() => control(() => promote(r.receiverId))}
                >
                  {t('saveAsSource')}
                </Button>
                <Button
                  variant="secondary"
                  size="sm"
                  title={t('removeReceiver')}
                  aria-label={t('removeReceiver')}
                  onClick={() => control(() => Api.removeReceiver(r.receiverId))}
                >
                  ✕
                </Button>
              </div>

              {editingId === r.receiverId && (
                <EditConnectionPanel
                  value={editTransport}
                  onChange={setEditTransport}
                  onCancel={() => setEditingId(null)}
                  onSave={() =>
                    control(async () => {
                      await Api.reconfigureReceiver(r.receiverId, editTransport)
                      setEditingId(null)
                    })
                  }
                />
              )}
            </Panel>
          ))}
        </div>
      </div>

      <ReceivedStreamView
        workspaceId={workspaceId}
        receiverId={activeReceiverId}
        receivers={receivers}
        // Before the first receiver, the pane says where Start receiver will listen — read from the form as it
        // stands, because the reach (this machine only, until someone says otherwise) is what a newcomer gets
        // wrong before pointing anything at it.
        noneYet={
          receivers.length === 0
            ? // i18n-keys: listensOn.thisMachine listensOn.everyInterface listensOn.address
              t('noneYet', { where: t(`listensOn.${listen.key}`, listen.params) })
            : null
        }
      />
    </div>
  )
}
