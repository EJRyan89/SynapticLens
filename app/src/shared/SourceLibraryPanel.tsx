import { useCallback, useEffect, useRef, useState, type ComponentPropsWithRef } from 'react'
import { useTranslation } from 'react-i18next'
import { useFocusOnMount } from './useFocusOnMount.js'
import { Api } from '../api/http.js'
import { onConnected, onSourcesChanged, trackSubscriptions } from '../api/signalr.js'
import {
  useSettings,
  DEFAULT_HL7_STANDARD,
  type Hl7StandardSetting,
} from '../settings/settingsContext.js'
import { Panel, Button, Input, Textarea } from './ui/index.js'
import TargetWarnings from './TargetWarnings.jsx'
import { useTargetWarningText, type TargetWarning } from './targetWarningText.js'
import { useFailureText } from './failureText.js'
import { useTargetLabel } from './conformanceTarget.js'
import AppTargetNote from './AppTargetNote.jsx'
import { useShellActions } from '../workspace/shellActions.js'
import { useLatestRequest, type Turn } from './useLatestRequest.js'

/**
 * An `Input` that takes the cursor as soon as it is rendered.
 *
 * Its own component on purpose: `useFocusOnMount` fires on *this* element's mount, so putting the hook in the
 * panel would run it when the panel appeared — long before the save box exists — and focus would never land.
 * That replaces `autoFocus`, which describes a page-load behaviour rather than "the user just opened this".
 */
function FocusOnAppear(props: ComponentPropsWithRef<'input'>) {
  const ref = useFocusOnMount<HTMLInputElement>()
  return <Input ref={ref} {...props} />
}

type Source = Awaited<ReturnType<typeof Api.listTemplates>>[number]
type LibraryFile = Awaited<ReturnType<typeof Api.listLibrary>>[number]

const shell = () => (typeof window !== 'undefined' ? window.synapticLens : undefined)

/**
 * The shared source list — imported files + promoted captures. Used by the Simulator to pick a source
 * to instance. Sources come from pasted content, the configured message-library folder (load), or
 * captures promoted from a Receiver; any source can be saved to the folder.
 */
export default function SourceLibraryPanel({
  selectedId,
  onSelect,
  autoSelectId,
}: {
  selectedId?: string
  onSelect?: (source: Source) => void
  /**
   * Select this source once, as soon as the list has loaded — how a tab opened from a Landing recent item
   * arrives already pointed at something. The lookup lives here because this is where the list is; making each
   * workspace resolve an id to a `Source` would mean a second fetch per caller of the same data.
   */
  autoSelectId?: string
}) {
  const { get } = useSettings()
  const { t } = useTranslation('library')
  const shellActions = useShellActions()
  const failureText = useFailureText()
  const libraryPath = get('hl7.simulator.libraryPath', '') as string
  const canReveal = !!shell()?.openPath
  const canOpenFile = !!shell()?.pickOpenFile

  const [sources, setSources] = useState<Source[]>([])
  const [importing, setImporting] = useState(false)
  const [text, setText] = useState('')
  const [libraryOpen, setLibraryOpen] = useState(false)
  const [files, setFiles] = useState<LibraryFile[]>([])
  // Why a list could not be read, shown in its place. Kept apart from `error`, which is about an action the user
  // took; these are about whether the lists themselves are true.
  const [filesError, setFilesError] = useState<string | null>(null)
  const [sourcesError, setSourcesError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [saving, setSaving] = useState<{ source: Source } | null>(null) // set while naming a save
  const [saveName, setSaveName] = useState('')
  const [error, setError] = useState<string | null>(null)
  // What the *last import from this panel* could not honour. Separate from the per-row record below: this one
  // answers "the thing you just did was checked against less than you selected", at the moment it can still be
  // acted on, while the rows answer the same question about sources registered earlier.
  const [importWarnings, setImportWarnings] = useState<TargetWarning[]>([])
  const textOf = useTargetWarningText()
  const targetLabel = useTargetLabel()

  /**
   * Run a library action and show any failure.
   *
   * These handlers wrapped their work in try/finally to clear the spinner but caught nothing, so importing a
   * malformed file reset the button and reported nothing at all.
   */
  const run = useCallback(
    (op: () => Promise<unknown>) => {
      setError(null)
      op().catch((e: unknown) => setError(failureText(e, String(t('error')))))
    },
    [t, failureText],
  )

  // Promise-chain form (rather than async/await) keeps setSources inside a callback, so the mount effect
  // below isn't calling setState synchronously. Returns the list so importers can select what they added.
  //
  // A failed read is said in the list's place, never shown as an empty list — "No sources yet" is a statement
  // about the library, and after a failure nobody looked. The empty-collection-as-failure-marker trap in
  // docs/guidelines/code-review.md.
  //
  // A callback because the mount effect below depends on it; its identity changes only with the language, which
  // re-reads the list harmlessly (the auto-selection is once-only).
  const refresh = useCallback(
    () =>
      Api.listTemplates()
        .then((list) => {
          setSourcesError(null)
          return list
        })
        .catch((e: unknown) => {
          setSourcesError(failureText(e, String(t('error'))))
          return [] as Source[]
        })
        .then((list) => {
          setSources(list)
          return list
        }),
    [failureText, t],
  )
  // Memoised on `libraryPath` so the effect below can depend on the function itself rather than on the value it
  // closes over. Behaviourally identical — the identity changes exactly when `libraryPath` does — but it lets
  // the dependency array say what it means instead of being silenced. A failure takes the list's place for the
  // same reason as the sources above: a folder that has gone away is not a folder with no files in it.
  const refreshFiles = useCallback(
    () =>
      Api.listLibrary(libraryPath)
        .then((list) => {
          setFiles(list)
          setFilesError(null)
        })
        .catch((e: unknown) => {
          setFiles([])
          setFilesError(failureText(e, String(t('error'))))
        }),
    [libraryPath, failureText, t],
  )

  /**
   * Bringing a source in *is* choosing it — loading a file (or pasting content) and then having to click the
   * result again reads as a no-op second step, and the caller's "pick a source first" validation stays unmet
   * in the meantime. So every import path selects what it just added.
   *
   * Unless the user chose something else while it was on its way: the turn is taken when the import *starts*, so a
   * later import or a click on another row supersedes it, and an import finishing late adds its source to the
   * list without taking the selection back.
   */
  const latestImport = useLatestRequest()
  const selectImported = async (templateId: string, turn: Turn) => {
    const answer = await turn(refresh())
    const added = answer.current ? answer.value.find((s) => s.templateId === templateId) : undefined
    if (added) onSelect?.(added)
  }

  // Held in refs so the mount effect can use them without taking them as dependencies — an inline `onSelect`
  // from a caller would otherwise re-run the load on every one of that caller's renders.
  const autoSelectRef = useRef({ id: autoSelectId, onSelect, done: false })
  useEffect(() => {
    autoSelectRef.current.id = autoSelectId
    autoSelectRef.current.onSelect = onSelect
  }, [autoSelectId, onSelect])

  useEffect(() => {
    void refresh().then((list) => {
      const auto = autoSelectRef.current
      // Once only: after this the selection belongs to the user, and re-applying it on a later refresh would
      // yank them back to where they started.
      if (auto.done || !auto.id) return
      const match = list.find((s) => s.templateId === auto.id)
      if (!match) return
      auto.done = true
      auto.onSelect?.(match)
    })
  }, [refresh])
  // The library is shared by every open tab, so a source another tab imports, generates or promotes has to reach
  // this list too — fetched once on mount, it would otherwise stay stale until the tab was reopened. The backend
  // announces every change; this panel's own imports hear it as well, which is a harmless second read.
  useEffect(() => trackSubscriptions([onSourcesChanged(() => void refresh())]), [refresh])
  // The hub does not replay, so a change announced before this window's connection came up — a Generator in
  // another tab finishing while it negotiated — or while it was down never reached the subscription above. Every
  // transition to connected, the first included, is a reason to read the list again.
  useEffect(() => onConnected(() => void refresh()), [refresh])
  useEffect(() => {
    if (libraryOpen) void refreshFiles()
  }, [libraryOpen, refreshFiles])

  // Validate imported sources under the user's selected conformance profile (same as the receiver does).
  const standard = get('hl7.standard', DEFAULT_HL7_STANDARD) as Hl7StandardSetting

  const doImport = async () => {
    if (!text.trim()) return
    // Cleared before the attempt, not only on success: a warning left over from the previous import would sit
    // beside this one's error and read as a statement about it.
    setImportWarnings([])
    const turn = latestImport.begin()
    const created = await Api.importContent(text, 'pasted.hl7', standard)
    setImportWarnings(created.targetWarnings)
    setText('')
    setImporting(false)
    await selectImported(created.templateId, turn)
  }

  const loadFile = async (file: LibraryFile) => {
    setBusy(true)
    setImportWarnings([])
    const turn = latestImport.begin()
    try {
      const created = await Api.importFromFile(file.filePath, standard)
      setImportWarnings(created.targetWarnings)
      await selectImported(created.templateId, turn)
      setLibraryOpen(false) // the pick is made — fold the browser away so the chosen source is what's left
    } finally {
      setBusy(false)
    }
  }

  /**
   * Import a file from anywhere through the native Open dialog. The same path a library Load takes once a file
   * is chosen — imported under the conformance target and selected — so the two cannot drift; only where the
   * path comes from differs. A cancelled dialog is not an error and changes nothing.
   */
  const openFile = async () => {
    const chosen = await shell()?.pickOpenFile()
    if (!chosen) return
    setBusy(true)
    setImportWarnings([])
    const turn = latestImport.begin()
    try {
      const created = await Api.importFromFile(chosen, standard)
      setImportWarnings(created.targetWarnings)
      await selectImported(created.templateId, turn)
    } finally {
      setBusy(false)
    }
  }

  const beginSave = (source: Source) => {
    setSaving({ source })
    setSaveName(source.name)
  }
  const confirmSave = async () => {
    if (!libraryPath || !saving || !saveName.trim()) return
    setBusy(true)
    try {
      await Api.saveToLibrary({
        dir: libraryPath,
        sourceId: saving.source.templateId,
        fileName: saveName.trim(),
        content: null, // saving by sourceId; content is resolved server-side
      })
      setSaving(null)
      if (libraryOpen) await refreshFiles()
    } finally {
      setBusy(false)
    }
  }

  const deleteFile = async (file: LibraryFile) => {
    if (
      typeof window !== 'undefined' &&
      window.confirm &&
      !window.confirm(t('confirmDelete', { fileName: file.fileName }))
    )
      return
    setBusy(true)
    try {
      await Api.deleteLibraryFile(libraryPath, file.fileName)
      await refreshFiles()
    } finally {
      setBusy(false)
    }
  }

  return (
    <Panel>
      {/* Sits above the sections so it is visible whichever one is open — an import failure and a library
          failure both land here. */}
      {error && <div className="px-3 pt-2 text-xs text-err">{error}</div>}
      {/* The import completed — this says what it was checked against, not that anything failed. */}
      {importWarnings.length > 0 && (
        <div className="px-3 pt-2">
          <TargetWarnings warnings={importWarnings} />
        </div>
      )}
      {/* Three ways in, each named for where it reads from: any file on disk, the library folder, or pasted
          text. "Library" means the folder and only the folder; what they all produce is a source. */}
      <div className="flex flex-wrap items-center justify-between gap-1 px-3 py-2 border-b border-edge">
        <span className="text-sm font-medium">{t('sources')}</span>
        <div className="flex flex-wrap gap-1">
          {canOpenFile && (
            <Button variant="secondary" size="sm" disabled={busy} onClick={() => run(openFile)}>
              {t('openFile')}
            </Button>
          )}
          <Button variant="secondary" size="sm" onClick={() => setLibraryOpen((o) => !o)}>
            {t('library')}
          </Button>
          <Button variant="secondary" size="sm" onClick={() => setImporting((o) => !o)}>
            {t('paste')}
          </Button>
        </div>
      </div>

      {importing && (
        <div className="p-2 border-b border-edge">
          <Textarea
            aria-label={t('a11y.pasteContent')}
            value={text}
            onChange={(e) => setText(e.target.value)}
            rows={4}
            placeholder={t('importPlaceholder')}
            className="w-full text-xs font-mono"
          />
          <Button size="sm" className="mt-1" onClick={() => run(doImport)}>
            {t('addSource')}
          </Button>
        </div>
      )}

      {libraryOpen && (
        <div className="p-2 border-b border-edge" aria-label={t('a11y.messageLibrary')}>
          {libraryPath ? (
            <>
              <div className="flex items-center justify-between mb-1 gap-2">
                <span className="text-xs text-muted font-mono truncate" title={libraryPath}>
                  {libraryPath}
                </span>
                <div className="flex gap-1 shrink-0">
                  {canReveal && (
                    <Button
                      variant="secondary"
                      size="sm"
                      // `openPath` resolves to the operating system's error message rather than rejecting,
                      // or to '' when it worked — so the answer is read, or a missing folder does nothing.
                      onClick={() =>
                        run(async () => {
                          const failure = await shell()?.openPath(libraryPath)
                          if (failure) setError(failure)
                        })
                      }
                    >
                      {t('openFolder')}
                    </Button>
                  )}
                  <Button variant="secondary" size="sm" onClick={() => void refreshFiles()}>
                    {t('refresh')}
                  </Button>
                </div>
              </div>
              {/* Outside the scrolling list and wrapped anywhere: the sentence carries the folder's path, and a
                  long path inside the list made it a scrollable region with nothing in it to focus. */}
              {filesError && (
                <p className="px-1 py-2 text-err text-xs wrap-anywhere">{filesError}</p>
              )}
              <ul className="max-h-40 overflow-auto text-sm">
                {files.map((f) => (
                  <li key={f.filePath} className="flex items-center gap-1 px-1 py-1">
                    {/* Wrapped, never truncated: exported names share long prefixes and differ near the end, so
                        an ellipsis cuts them down to identical rows in this sidebar. */}
                    <span className="min-w-0 flex-1 wrap-anywhere" title={f.fileName}>
                      {f.fileName}
                    </span>
                    <Button
                      variant="secondary"
                      size="sm"
                      disabled={busy}
                      onClick={() => run(() => loadFile(f))}
                    >
                      {t('load')}
                    </Button>
                    {canReveal && (
                      <button
                        aria-label={t('a11y.reveal', { name: f.fileName })}
                        title={t('revealTitle')}
                        className="px-1 text-muted hover:text-content"
                        onClick={() => run(async () => shell()?.showItem(f.filePath))}
                      >
                        ⧉
                      </button>
                    )}
                    <button
                      aria-label={t('a11y.deleteFile', { name: f.fileName })}
                      data-testid={`delete-${f.fileName}`}
                      title={t('deleteTitle')}
                      className="px-1 text-muted hover:text-err disabled:opacity-50"
                      disabled={busy}
                      onClick={() => run(() => deleteFile(f))}
                    >
                      ✕
                    </button>
                  </li>
                ))}
                {!filesError && files.length === 0 && (
                  <li className="px-1 py-2 text-muted text-xs">{t('noFiles')}</li>
                )}
              </ul>
            </>
          ) : (
            <p className="text-xs text-muted">{t('setFolderHint')}</p>
          )}
        </div>
      )}

      {saving && (
        <div className="p-2 border-b border-edge" aria-label={t('a11y.saveToLibrary')}>
          <div className="text-xs text-muted mb-1">{t('saveAs', { name: saving.source.name })}</div>
          <div className="flex gap-1">
            <FocusOnAppear
              aria-label={t('a11y.fileName')}
              data-testid="save-name"
              value={saveName}
              onChange={(e) => setSaveName(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === 'Enter') run(confirmSave)
                if (e.key === 'Escape') setSaving(null)
              }}
              placeholder="name.hl7"
              className="flex-1 text-xs font-mono"
            />
            <Button size="sm" disabled={busy || !saveName.trim()} onClick={() => run(confirmSave)}>
              {t('save')}
            </Button>
            <Button variant="secondary" size="sm" onClick={() => setSaving(null)}>
              {t('cancel')}
            </Button>
          </div>
        </div>
      )}

      <ul className="max-h-48 overflow-auto text-sm">
        {sources.map((s) => (
          <li key={s.templateId} className="flex items-center">
            {/* Selected must not collide with hover (both were bg-surface2): an accent rail + tint reads as
                "this is the one" even while the pointer is elsewhere. */}
            <button
              aria-pressed={selectedId === s.templateId}
              className={`flex-1 text-left px-3 py-1.5 border-l-2 transition-colors ${
                selectedId === s.templateId
                  ? 'border-accent bg-surface-selected font-medium'
                  : 'border-transparent hover:bg-surface2'
              }`}
              onClick={() => {
                latestImport.supersede()
                onSelect?.(s)
              }}
            >
              {s.name}{' '}
              {/* The counts are a verdict under one target, reached when the source was added — the same set can
                  fare differently under the target its messages claim. Said on hover and to assistive tech, so a
                  count is never read as a verdict in general. */}
              <span
                className="text-muted"
                title={
                  s.standard
                    ? t('countsTarget', {
                        target: targetLabel(s.standard as Hl7StandardSetting),
                      })
                    : undefined
                }
              >
                ({t('msgs', { count: s.messageCount })}
                {s.errorCount ? t('errs', { count: s.errorCount }) : ''})
              </span>
              {s.standard && (
                <span className="sr-only">
                  {t('countsTarget', { target: targetLabel(s.standard as Hl7StandardSetting) })}
                </span>
              )}
              {/* The counts to the left were reached under whatever was actually applied, so a source whose
                  target fell short has to say so here — otherwise the row keeps quoting them long after the
                  import notice has gone, and the Validator disagrees with it for no visible reason. The mark is
                  decorative; the sentence goes to assistive tech, composed by the same helper the list uses. */}
              {s.targetWarnings.length > 0 && (
                <>
                  <span
                    aria-hidden="true"
                    className="text-warn"
                    data-testid={`target-shortfall-${s.templateId}`}
                  >
                    {' ⚠'}
                  </span>
                  <span className="sr-only">{s.targetWarnings.map(textOf).join(' ')}</span>
                </>
              )}
            </button>
            {libraryPath && (
              <button
                aria-label={t('a11y.saveSource', { name: s.name })}
                data-testid={`save-source-${s.templateId}`}
                title={t('a11y.saveSourceTitle')}
                className="px-2 text-muted hover:text-content disabled:opacity-50"
                disabled={busy}
                onClick={() => beginSave(s)}
              >
                ⤓
              </button>
            )}
          </li>
        ))}
        {/* Says where a source comes from, because this is the first thing a newcomer's Simulator or Validator
            shows them, and "none" alone leaves them to find the three ways in — and the fourth, a Generator tab. */}
        {!sourcesError && sources.length === 0 && (
          <li className="px-3 py-2 text-muted text-xs">
            {t('noSources')}
            {shellActions && (
              <Button
                variant="secondary"
                size="sm"
                className="mt-2 block"
                onClick={() => shellActions.openWorkspace('Generator')}
              >
                {t('openGenerator')}
              </Button>
            )}
          </li>
        )}
      </ul>
      {/* Outside the scrolling list, for the same reason as the folder's failure above. */}
      {sourcesError && <p className="px-3 py-2 text-err text-xs wrap-anywhere">{sourcesError}</p>}
      <div className="px-3 py-2 border-t border-edge">
        <AppTargetNote what="imports" />
      </div>
    </Panel>
  )
}
