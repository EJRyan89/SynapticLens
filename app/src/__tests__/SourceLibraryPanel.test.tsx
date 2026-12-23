import { act, render, screen, fireEvent, waitFor } from '@testing-library/react'
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'

// Bare mocks here; every implementation is (re)established in beforeEach. `vi.clearAllMocks()` clears calls
// but NOT `*Once` queues or overridden implementations, so defining them here would let one test's sequence
// leak into the next.
vi.mock('../api/http.js', () => ({
  Api: {
    listTemplates: vi.fn(),
    listLibrary: vi.fn(),
    importFromFile: vi.fn(),
    saveToLibrary: vi.fn(),
    deleteLibraryFile: vi.fn(),
    importContent: vi.fn(),
  },
}))

// The library is app-global, so the panel listens for `SourcesChanged`; captured here so a test can say another
// tab added a source.
const sourcesChanged = new Set<() => void>()
// And the connection's "connected" signal: an add announced before the hub was up never reached this panel.
const connectedListeners = new Set<() => void>()
vi.mock('../api/signalr.js', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/signalr.js')>()),
  onConnected: (listener: () => void) => {
    connectedListeners.add(listener)
    return () => connectedListeners.delete(listener)
  },
  onSourcesChanged: vi.fn((handler: () => void) => {
    sourcesChanged.add(handler)
    return Promise.resolve(() => sourcesChanged.delete(handler))
  }),
}))

import { Api } from '../api/http.js'
import { deferred } from '../test/deferred.js'
import SourceLibraryPanel from '../shared/SourceLibraryPanel.jsx'
import { SettingsProvider } from '../settings/SettingsProvider.jsx'
import { ShellActionsContext, type ShellActions } from '../workspace/shellActions.js'

type Source = Awaited<ReturnType<typeof Api.listTemplates>>[number]
type TargetWarning = Source['targetWarnings'][number]

// A profile applied over a version it is not defined over — the shortfall an operator reaches in two clicks
// from the HL7 settings tab, and the one these rows exist to keep visible.
const versionMismatch: TargetWarning = {
  kind: 'ProfileNotDefinedOverVersion',
  subject: 'pcd-dec',
  requiredVersion: 'V26',
}

const source = (
  templateId: string,
  name: string,
  messageCount = 3,
  targetWarnings: TargetWarning[] = [],
): Source => ({
  templateId,
  name,
  messageCount,
  errorCount: 0,
  warningCount: 0,
  standard: { version: 'V26', profiles: [{ profileId: 'pcd-dec' }] },
  targetWarnings,
  claimedTarget: null,
})

const renderPanel = (onSelect: (s: Source) => void = () => {}, selectedId?: string) =>
  render(
    <SettingsProvider>
      <SourceLibraryPanel onSelect={onSelect} selectedId={selectedId} />
    </SettingsProvider>,
  )

beforeEach(() => {
  localStorage.clear()
  vi.clearAllMocks()

  vi.mocked(Api.listTemplates)
    .mockReset()
    .mockResolvedValue([source('t1', 'ADT')])
  vi.mocked(Api.listLibrary)
    .mockReset()
    .mockResolvedValue([
      {
        fileName: 'adt.hl7',
        filePath: 'C:/lib/adt.hl7',
        sizeBytes: 10,
        modifiedUtc: '2026-01-01T00:00:00Z',
      },
    ])
  vi.mocked(Api.importFromFile).mockReset().mockResolvedValue({
    templateId: 't2',
    name: 'adt.hl7',
    messageCount: 5,
    validationResults: [],
    targetWarnings: [],
  })
  vi.mocked(Api.importContent).mockReset().mockResolvedValue({
    templateId: 't3',
    name: 'pasted.hl7',
    messageCount: 1,
    validationResults: [],
    targetWarnings: [],
  })
  vi.mocked(Api.saveToLibrary)
    .mockReset()
    .mockResolvedValue({ filePath: 'C:/lib/ADT.hl7', fileName: 'ADT.hl7' })
  vi.mocked(Api.deleteLibraryFile).mockReset().mockResolvedValue({ deleted: true })

  localStorage.setItem(
    'synapticlens.settings',
    JSON.stringify({
      version: 1,
      common: { theme: 'system', restoreTabsOnLaunch: false },
      hl7: { simulator: { libraryPath: 'C:/lib' } },
    }),
  )
})

describe('SourceLibraryPanel message library', () => {
  it('lists library files and loads one as a source', async () => {
    renderPanel()
    await screen.findByText('ADT')

    fireEvent.click(screen.getByRole('button', { name: 'Library' }))
    await waitFor(() => expect(Api.listLibrary).toHaveBeenCalledWith('C:/lib'))
    await screen.findByText('adt.hl7')

    fireEvent.click(screen.getByRole('button', { name: 'Load' }))
    // Imported under the user's conformance profile (the default here), so the library error count respects it.
    await waitFor(() =>
      expect(Api.importFromFile).toHaveBeenCalledWith('C:/lib/adt.hl7', {
        version: 'V26',
        profiles: [{ profileId: 'pcd-dec' }],
      }),
    )
    expect(Api.listTemplates).toHaveBeenCalledTimes(2) // refreshed after load
  })

  it('loading a file selects it, so no second click is needed', async () => {
    // The freshly-loaded source only exists on the post-load refresh.
    vi.mocked(Api.listTemplates)
      .mockResolvedValueOnce([source('t1', 'ADT')])
      .mockResolvedValueOnce([source('t1', 'ADT'), source('t2', 'adt.hl7', 5)])
    const onSelect = vi.fn()
    renderPanel(onSelect)
    await screen.findByText('ADT')

    fireEvent.click(screen.getByRole('button', { name: 'Library' }))
    await screen.findByRole('button', { name: 'Load' })
    fireEvent.click(screen.getByRole('button', { name: 'Load' }))

    await waitFor(() =>
      expect(onSelect).toHaveBeenCalledWith(
        expect.objectContaining({ templateId: 't2', name: 'adt.hl7' }),
      ),
    )
    // ...and the browser folds away, leaving the chosen source as what's on screen.
    await waitFor(() =>
      expect(screen.queryByRole('button', { name: 'Load' })).not.toBeInTheDocument(),
    )
  })

  it('pasted content is selected once imported', async () => {
    vi.mocked(Api.listTemplates)
      .mockResolvedValueOnce([])
      .mockResolvedValueOnce([source('t3', 'pasted.hl7', 1)])
    const onSelect = vi.fn()
    renderPanel(onSelect)

    fireEvent.click(screen.getByRole('button', { name: 'Paste' }))
    fireEvent.change(await screen.findByLabelText('Messages to paste'), {
      target: { value: 'MSH|^~\\&|A' },
    })
    fireEvent.click(screen.getByRole('button', { name: 'Add source' }))

    await waitFor(() =>
      expect(onSelect).toHaveBeenCalledWith(expect.objectContaining({ templateId: 't3' })),
    )
  })

  it('marks the selected source distinctly from the others', async () => {
    renderPanel(() => {}, 't1')
    // Anchored: the save control's label ("Save ADT to library") also contains the source name.
    const row = await screen.findByRole('button', { name: /^ADT/ })

    expect(row).toHaveAttribute('aria-pressed', 'true')
    // The selected state must not be the hover colour, bg-surface2.
    expect(row.className).toContain('border-accent')
    expect(row.className).not.toContain('hover:bg-surface2')
    // A token, not an alpha blend: themeContrast.test.ts reads `--name: #hex` declarations, so `bg-accent/15`
    // was a background nothing measured — and it left the muted counts inside this row at 4.36:1.
    expect(row.className).toContain('bg-surface-selected')
    expect(row.className).not.toMatch(/bg-accent\//)
  })

  it('prompts for a file name and saves the source under it', async () => {
    renderPanel()
    await screen.findByText('ADT')

    fireEvent.click(screen.getByTestId('save-source-t1'))
    const input = await screen.findByTestId('save-name')
    expect(input).toHaveValue('ADT') // defaults to the source name

    fireEvent.change(input, { target: { value: 'custom-name' } })
    fireEvent.click(screen.getByRole('button', { name: 'Save' }))

    await waitFor(() =>
      expect(Api.saveToLibrary).toHaveBeenCalledWith({
        dir: 'C:/lib',
        sourceId: 't1',
        fileName: 'custom-name',
        content: null,
      }),
    )
  })

  it('puts the cursor in the name box as soon as it appears', async () => {
    renderPanel()
    await screen.findByText('ADT')

    fireEvent.click(screen.getByTestId('save-source-t1'))
    // Focus lands here because the box was just revealed by the user's click — not via `autoFocus`, which is a
    // page-load concept and is what jsx-a11y's no-autofocus rule is actually warning about.
    expect(document.activeElement).toBe(await screen.findByTestId('save-name'))
  })

  it('deletes a library file after confirmation', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    renderPanel()
    await screen.findByText('ADT')

    fireEvent.click(screen.getByRole('button', { name: 'Library' }))
    await screen.findByText('adt.hl7')

    fireEvent.click(screen.getByTestId('delete-adt.hl7'))
    // Folder and name, not the joined path the row happens to carry: the backend reduces the name to its leaf,
    // so passing `file.filePath` would have the whole path collapse to a leaf and delete nothing.
    await waitFor(() => expect(Api.deleteLibraryFile).toHaveBeenCalledWith('C:/lib', 'adt.hl7'))
  })

  /**
   * The row's counts were reached under whatever was actually applied, so a source whose target fell short has
   * to keep saying so — long after the import notice has gone. Without this the library and the Validator
   * disagree about the same source with nothing on screen to explain it.
   *
   * Asserted as the pair: the marked row *and* an unmarked one, because a marker that always renders would
   * satisfy the first assertion alone and mean nothing.
   */
  it('marks a source whose registering target was not fully honoured, and only that one', async () => {
    vi.mocked(Api.listTemplates).mockResolvedValue([
      source('t1', 'ADT'),
      source('t9', 'under-a-short-target', 3, [versionMismatch]),
    ])
    renderPanel()
    await screen.findByText('under-a-short-target')

    expect(screen.getByTestId('target-shortfall-t9')).toBeInTheDocument()
    expect(screen.queryByTestId('target-shortfall-t1')).not.toBeInTheDocument()

    // The mark is decorative; the sentence is what assistive tech reads, and it names the profile. Anchored,
    // because the row's own "Save <name> to library" control carries the name too.
    expect(screen.getByRole('button', { name: /^under-a-short-target/ })).toHaveTextContent(
      'pcd-dec',
    )
  })

  /** And the import that caused it says so at the moment the operator can still act. */
  it('reports what the target could not honour after an import', async () => {
    vi.mocked(Api.importContent).mockResolvedValue({
      templateId: 't3',
      name: 'pasted.hl7',
      messageCount: 1,
      validationResults: [],
      targetWarnings: [versionMismatch],
    })
    renderPanel()
    await screen.findByText('ADT')

    fireEvent.click(screen.getByRole('button', { name: 'Paste' }))
    fireEvent.change(await screen.findByLabelText('Messages to paste'), {
      target: { value: 'MSH|^~\\&|A' },
    })
    fireEvent.click(screen.getByRole('button', { name: 'Add source' }))

    expect(await screen.findByTestId('target-warnings')).toHaveTextContent('pcd-dec')
  })
})

/**
 * "Library" names the folder on disk and nothing else; the loaded sets are "Sources". One word for both makes the
 * paste box's submit read as a file write when it registers a source and writes nothing.
 */
// A newcomer's library is empty, and the panel is the first thing the Simulator and the Validator show them.
describe('SourceLibraryPanel before the first source', () => {
  const renderInShell = (shell: ShellActions) =>
    render(
      <ShellActionsContext.Provider value={shell}>
        <SettingsProvider>
          <SourceLibraryPanel />
        </SettingsProvider>
      </ShellActionsContext.Provider>,
    )

  it('says where a source comes from, not only that there is none', async () => {
    vi.mocked(Api.listTemplates).mockResolvedValue([])
    renderPanel()

    expect(
      await screen.findByText(
        /No sources yet\. Bring a message set in with Open file…, Library or Paste above/,
      ),
    ).toBeInTheDocument()
  })

  it('opens a Generator, when there is a shell to ask', async () => {
    vi.mocked(Api.listTemplates).mockResolvedValue([])
    const shell = { openWorkspace: vi.fn(), openSettings: vi.fn() }
    renderInShell(shell)

    fireEvent.click(await screen.findByRole('button', { name: 'Open a Generator' }))

    expect(shell.openWorkspace).toHaveBeenCalledWith('Generator')
  })

  it('offers no Generator without a shell, and none once there are sources', async () => {
    vi.mocked(Api.listTemplates).mockResolvedValue([])
    const { unmount } = renderPanel()
    await screen.findByText(/No sources yet/)
    expect(screen.queryByRole('button', { name: 'Open a Generator' })).not.toBeInTheDocument()
    unmount()

    vi.mocked(Api.listTemplates).mockResolvedValue([source('t1', 'ADT')])
    renderInShell({ openWorkspace: vi.fn(), openSettings: vi.fn() })
    await screen.findByText('ADT')
    expect(screen.queryByRole('button', { name: 'Open a Generator' })).not.toBeInTheDocument()
  })

  it('names the target an import is checked against', async () => {
    renderPanel()

    expect(
      await screen.findByText(/Imports are checked against HL7 v2\.6 · DEC/),
    ).toBeInTheDocument()
  })
})

// The library is shared by every open tab, so a source one of them adds has to reach the others' lists — without
// reopening the tab, which is the only way a list caught up before.
describe('SourceLibraryPanel when another tab adds a source', () => {
  it('re-reads its list when the library changes elsewhere', async () => {
    renderPanel()
    await screen.findByText('ADT')
    vi.mocked(Api.listTemplates).mockResolvedValue([
      source('t1', 'ADT'),
      source('g1', 'generated-ORU'),
    ])

    await act(async () => {
      for (const handler of sourcesChanged) handler()
    })

    expect(await screen.findByText('generated-ORU')).toBeInTheDocument()
  })

  /**
   * The order the live connection can take: another tab generates a set, the library announces it, and only then
   * does this window's hub connection come up. The announcement never reached the panel, so the connect itself has
   * to be the reason to read the list again.
   */
  it('re-reads its list when the live connection comes up, since a change announced before then is lost', async () => {
    renderPanel()
    await screen.findByText('ADT')
    vi.mocked(Api.listTemplates).mockResolvedValue([
      source('t1', 'ADT'),
      source('g1', 'generated-ORU'),
    ])

    await act(async () => {
      for (const listener of connectedListeners) listener()
    })

    expect(await screen.findByText('generated-ORU')).toBeInTheDocument()
  })

  it('stops listening once it is gone', async () => {
    const { unmount } = renderPanel()
    await screen.findByText('ADT')
    expect(sourcesChanged.size).toBe(1)
    expect(connectedListeners.size).toBe(1)

    unmount()
    await act(async () => {})
    expect(sourcesChanged.size).toBe(0)
    expect(connectedListeners.size).toBe(0)
  })
})

// The empty-collection-as-failure-marker trap in docs/guidelines/code-review.md: both lists turned a failed read
// into an empty one, so a folder that had gone away read as "no files here".
describe('SourceLibraryPanel when a list cannot be read', () => {
  const refusal = (kind: string, params: Record<string, string>) => ({
    isAxiosError: true,
    response: { data: { kind, params, detail: 'SERVER ENGLISH' } },
  })

  it('names a library folder that does not exist, instead of saying it holds no files', async () => {
    vi.mocked(Api.listLibrary).mockRejectedValue(refusal('LibraryDirNotFound', { path: 'C:/lib' }))
    renderPanel()
    await screen.findByText('ADT')

    fireEvent.click(screen.getByRole('button', { name: 'Library' }))

    expect(await screen.findByText(/The library folder C:\/lib does not exist/)).toBeInTheDocument()
    expect(screen.queryByText(/No HL7 files/)).not.toBeInTheDocument()
  })

  it('says the sources could not be read, instead of saying there are none', async () => {
    vi.mocked(Api.listTemplates).mockRejectedValue({
      isAxiosError: true,
      code: 'ERR_NETWORK',
      message: 'Network Error',
    })
    renderPanel()

    expect(
      await screen.findByText('The SynapticLens service is not answering.'),
    ).toBeInTheDocument()
    expect(screen.queryByText(/No sources yet/)).not.toBeInTheDocument()
  })

  it('says why Open folder did nothing, when the operating system could not open it', async () => {
    // `shell.openPath` does not throw: it resolves to an error message, or to '' when it worked — so a folder that
    // is not there made the button do nothing at all.
    window.synapticLens = {
      openPath: vi.fn(() => Promise.resolve('Failed to open path')),
    } as unknown as Window['synapticLens']
    try {
      renderPanel()
      await screen.findByText('ADT')
      fireEvent.click(screen.getByRole('button', { name: 'Library' }))

      fireEvent.click(await screen.findByRole('button', { name: 'Open folder' }))

      expect(await screen.findByText('Failed to open path')).toBeInTheDocument()
    } finally {
      delete window.synapticLens
    }
  })

  it('says so when revealing a file is refused, and asks for that file', async () => {
    // `showItem` answers through `ipcRenderer.invoke`, so a refusal arrives as a rejected promise — which a
    // fire-and-forget click would leave unhandled, with nothing on screen.
    const showItem = vi.fn(() => Promise.reject(new Error('Refused shell:show-item')))
    window.synapticLens = { openPath: vi.fn(), showItem } as unknown as Window['synapticLens']
    try {
      renderPanel()
      await screen.findByText('ADT')
      fireEvent.click(screen.getByRole('button', { name: 'Library' }))

      fireEvent.click(await screen.findByRole('button', { name: 'Reveal adt.hl7' }))

      expect(showItem).toHaveBeenCalledWith('C:/lib/adt.hl7')
      expect(await screen.findByText('Refused shell:show-item')).toBeInTheDocument()
    } finally {
      delete window.synapticLens
    }
  })

  it('clears the failure once a later read succeeds', async () => {
    vi.mocked(Api.listLibrary).mockRejectedValueOnce(
      refusal('LibraryDirNotFound', { path: 'C:/lib' }),
    )
    renderPanel()
    await screen.findByText('ADT')
    fireEvent.click(screen.getByRole('button', { name: 'Library' }))
    await screen.findByText(/does not exist/)

    fireEvent.click(screen.getByRole('button', { name: 'Refresh' }))

    expect(await screen.findByText('adt.hl7')).toBeInTheDocument()
    expect(screen.queryByText(/does not exist/)).not.toBeInTheDocument()
  })
})

describe('SourceLibraryPanel vocabulary', () => {
  it('calls the loaded sets Sources and keeps Library for the folder', async () => {
    renderPanel()
    await screen.findByText('ADT')

    expect(screen.getByText('Sources')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Library' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Paste' })).toBeInTheDocument()
    expect(screen.queryByText(/source library/i)).not.toBeInTheDocument()
  })
})

/**
 * An import selects what it added, but only while nothing has been chosen since it started: the selection is the
 * user's latest intent, and an import finishing late must not take it back.
 */
describe('SourceLibraryPanel when an import finishes after another pick', () => {
  type Imported = Awaited<ReturnType<typeof Api.importFromFile>>
  const imported = (templateId: string, name: string): Imported => ({
    templateId,
    name,
    messageCount: 5,
    validationResults: [],
    targetWarnings: [],
  })

  const openLibrary = async () => {
    fireEvent.click(screen.getByRole('button', { name: 'Library' }))
    return screen.findByRole('button', { name: 'Load' })
  }

  it('leaves the row the user clicked while the import was on its way', async () => {
    const load = deferred<Imported>()
    vi.mocked(Api.importFromFile).mockReturnValueOnce(load.promise)
    vi.mocked(Api.listTemplates)
      .mockResolvedValueOnce([source('t1', 'ADT')])
      .mockResolvedValueOnce([source('t1', 'ADT'), source('t2', 'adt.hl7', 5)])
    const onSelect = vi.fn()
    renderPanel(onSelect)
    await screen.findByText('ADT')
    fireEvent.click(await openLibrary())

    fireEvent.click(screen.getByRole('button', { name: /^ADT/ }))
    await act(async () => load.resolve(imported('t2', 'adt.hl7')))

    // Added to the list, which is the library's business; not selected, which was the user's.
    expect(await screen.findByRole('button', { name: /^adt\.hl7/ })).toBeInTheDocument()
    expect(onSelect).toHaveBeenCalledTimes(1)
    expect(onSelect).toHaveBeenCalledWith(expect.objectContaining({ templateId: 't1' }))
  })

  it('leaves the row the user clicked while the list was being re-read', async () => {
    const reread = deferred<Source[]>()
    vi.mocked(Api.listTemplates)
      .mockResolvedValueOnce([source('t1', 'ADT')])
      .mockReturnValueOnce(reread.promise)
    const onSelect = vi.fn()
    renderPanel(onSelect)
    await screen.findByText('ADT')
    fireEvent.click(await openLibrary())
    await waitFor(() => expect(Api.listTemplates).toHaveBeenCalledTimes(2))

    fireEvent.click(screen.getByRole('button', { name: /^ADT/ }))
    await act(async () => reread.resolve([source('t1', 'ADT'), source('t2', 'adt.hl7', 5)]))

    expect(onSelect).toHaveBeenCalledTimes(1)
    expect(onSelect).toHaveBeenCalledWith(expect.objectContaining({ templateId: 't1' }))
  })

  it('selects the later import when an earlier one finishes last', async () => {
    const paste = deferred<Imported>()
    vi.mocked(Api.importContent).mockReturnValueOnce(paste.promise)
    vi.mocked(Api.listTemplates)
      .mockResolvedValueOnce([source('t1', 'ADT')])
      .mockResolvedValue([
        source('t1', 'ADT'),
        source('t2', 'adt.hl7', 5),
        source('t3', 'pasted.hl7', 1),
      ])
    const onSelect = vi.fn()
    renderPanel(onSelect)
    await screen.findByText('ADT')
    fireEvent.click(screen.getByRole('button', { name: 'Paste' }))
    fireEvent.change(await screen.findByLabelText('Messages to paste'), {
      target: { value: 'MSH|^~\\&|A' },
    })
    fireEvent.click(screen.getByRole('button', { name: 'Add source' }))

    fireEvent.click(await openLibrary())
    await waitFor(() =>
      expect(onSelect).toHaveBeenCalledWith(expect.objectContaining({ templateId: 't2' })),
    )
    await act(async () => paste.resolve(imported('t3', 'pasted.hl7')))

    expect(onSelect).toHaveBeenCalledTimes(1)
  })
})

describe('SourceLibraryPanel opening a file from anywhere', () => {
  afterEach(() => {
    // The bridge is a global: left behind, it would send every later test down the Electron path.
    delete window.synapticLens
  })

  it('offers no Open file button without the desktop bridge', async () => {
    renderPanel()
    await screen.findByText('ADT')

    expect(screen.queryByRole('button', { name: 'Open file…' })).not.toBeInTheDocument()
  })

  it('imports the chosen file under the conformance target and selects it', async () => {
    const pickOpenFile = vi.fn(async () => '/home/me/exports/adt-feed.txt')
    window.synapticLens = { pickOpenFile } as unknown as Window['synapticLens']
    vi.mocked(Api.listTemplates)
      .mockResolvedValueOnce([source('t1', 'ADT')])
      .mockResolvedValueOnce([source('t1', 'ADT'), source('t2', 'adt-feed.txt', 5)])
    vi.mocked(Api.importFromFile).mockResolvedValue({
      templateId: 't2',
      name: 'adt-feed.txt',
      messageCount: 5,
      validationResults: [],
      targetWarnings: [versionMismatch],
    })
    const onSelect = vi.fn()
    renderPanel(onSelect)
    await screen.findByText('ADT')

    fireEvent.click(screen.getByRole('button', { name: 'Open file…' }))

    await waitFor(() =>
      expect(onSelect).toHaveBeenCalledWith(expect.objectContaining({ templateId: 't2' })),
    )
    expect(Api.importFromFile).toHaveBeenCalledWith('/home/me/exports/adt-feed.txt', {
      version: 'V26',
      profiles: [{ profileId: 'pcd-dec' }],
    })
    // The same notice a Load or a paste gives: this is where the operator can still act on it.
    expect(await screen.findByTestId('target-warnings')).toHaveTextContent('pcd-dec')
  })

  it('does nothing when the dialog is cancelled', async () => {
    const pickOpenFile = vi.fn(async () => null)
    window.synapticLens = { pickOpenFile } as unknown as Window['synapticLens']
    renderPanel()
    await screen.findByText('ADT')

    fireEvent.click(screen.getByRole('button', { name: 'Open file…' }))

    await waitFor(() => expect(pickOpenFile).toHaveBeenCalled())
    expect(Api.importFromFile).not.toHaveBeenCalled()
  })

  it('reports a file that could not be imported', async () => {
    window.synapticLens = {
      pickOpenFile: vi.fn(async () => '/gone.hl7'),
    } as unknown as Window['synapticLens']
    vi.mocked(Api.importFromFile).mockRejectedValue(
      new Error('Provide Content or an existing FilePath.'),
    )
    renderPanel()
    await screen.findByText('ADT')

    fireEvent.click(screen.getByRole('button', { name: 'Open file…' }))

    expect(await screen.findByText(/existing FilePath/)).toBeInTheDocument()
  })
})

/**
 * A source's error count is a verdict reached under one particular target, and the same set can fare
 * differently under another — the one its messages claim, say. The row says which, so its count never reads as
 * a verdict in general.
 */
describe('SourceLibraryPanel counts and their target', () => {
  it('names the target a source was checked against beside its counts', async () => {
    vi.mocked(Api.listTemplates).mockResolvedValue([
      {
        ...source('t7', 'pump.txt', 1),
        errorCount: 4,
        standard: { version: 'V26', profiles: [{ profileId: 'pcd-dec' }] },
      } as unknown as Source,
    ])
    renderPanel()

    const counts = await screen.findByTitle(
      'Counts from when it was added, checked against HL7 v2.6 · DEC',
    )
    expect(counts).toHaveTextContent('1 msg, 4 err')
  })
})
