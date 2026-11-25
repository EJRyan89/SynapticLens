import { act, render, screen, fireEvent, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import '../i18n/index.js'
import { dismissNotice, getNotices, raiseNotice } from '../shared/appNotices.js'
import Notices from '../workspace/Notices.js'

// Failures with nowhere else to be said: an action the shell took, or a save that did not happen. The console is
// read by nobody using the app, so a settings save that failed there is found out about only once the settings are
// gone.

// The store is module state, so each test leaves it empty — through the same dismissal the UI uses, rather than a
// reset that would exist only for this file.
afterEach(() => {
  act(() => {
    for (const notice of getNotices()) dismissNotice(notice.id)
  })
})

describe('Notices', () => {
  it('shows nothing until something is raised', () => {
    const { container } = render(<Notices />)
    expect(container).toBeEmptyDOMElement()
  })

  it('says what failed, in the reader’s language, with the reason beneath it', () => {
    render(<Notices />)
    act(() => raiseNotice('settingsNotSaved', 'EACCES: permission denied'))

    const alert = screen.getByRole('alert')
    expect(alert).toHaveTextContent('Your settings were not saved')
    expect(alert).toHaveTextContent('EACCES: permission denied')
  })

  it('keeps one notice per failure, holding the latest reason, rather than stacking repeats', () => {
    // A settings save is attempted on every change, so a disk that stays read-only would otherwise add a line per
    // keystroke.
    render(<Notices />)
    act(() => {
      raiseNotice('settingsNotSaved', 'first')
      raiseNotice('settingsNotSaved', 'second')
      raiseNotice('openTabFailed', 'the service is not answering')
    })

    const alerts = screen.getAllByRole('alert')
    expect(alerts).toHaveLength(2)
    expect(alerts[0]).toHaveTextContent('second')
  })

  it('says so when the main process reports a write that failed after the save had resolved', () => {
    // The disk write happens on a timer in the main process, so this is the only road such a failure has.
    let report: ((failure: { what: 'settings' | 'session'; reason: string }) => void) | null = null
    const stop = vi.fn()
    window.synapticLens = {
      onPersistFailed: (cb: typeof report) => {
        report = cb
        return stop
      },
    } as unknown as Window['synapticLens']

    const { unmount } = render(<Notices />)
    act(() => report?.({ what: 'session', reason: 'EPERM: operation not permitted' }))
    act(() => report?.({ what: 'settings', reason: 'disk full' }))

    expect(getNotices().map((n) => [n.kind, n.detail])).toEqual([
      ['sessionNotSaved', 'EPERM: operation not permitted'],
      ['settingsNotSaved', 'disk full'],
    ])
    unmount()
    expect(stop).toHaveBeenCalled()
    delete window.synapticLens
  })

  it('says which files could not be read at launch, and where the originals were kept', async () => {
    // The stores open before any window exists, so the window pulls what was set aside rather than being told.
    window.synapticLens = {
      getReadFailures: () =>
        Promise.resolve([
          { what: 'settings', keptAs: 'C:\\cfg\\settings.json.corrupt-1', reason: 'bad json' },
          { what: 'session', keptAs: 'C:\\cfg\\session.json.corrupt-1', reason: 'bad shape' },
        ]),
    } as unknown as Window['synapticLens']

    render(<Notices />)

    await waitFor(() => expect(getNotices()).toHaveLength(2))
    expect(getNotices().map((n) => [n.kind, n.detail])).toEqual([
      ['settingsNotRead', 'C:\\cfg\\settings.json.corrupt-1: bad json'],
      ['sessionNotRead', 'C:\\cfg\\session.json.corrupt-1: bad shape'],
    ])
    expect(screen.getAllByRole('alert')[0]).toHaveTextContent(
      'Your settings could not be read, so the defaults are in use',
    )
    expect(screen.getAllByRole('alert')[1]).toHaveTextContent(
      'Your tabs from last time could not be read',
    )
    delete window.synapticLens
  })

  it('reports, rather than swallows, a read of the failures that is itself rejected', async () => {
    const reported = vi.spyOn(console, 'error').mockImplementation(() => {})
    window.synapticLens = {
      getReadFailures: () => Promise.reject(new Error('ipc gone')),
    } as unknown as Window['synapticLens']

    render(<Notices />)

    await waitFor(() => expect(reported).toHaveBeenCalled())
    expect(getNotices()).toEqual([])
    reported.mockRestore()
    delete window.synapticLens
  })

  it('goes away when dismissed, and only that one', () => {
    render(<Notices />)
    act(() => {
      raiseNotice('themeNotSaved', 'disk full')
      raiseNotice('closeTabFailed', 'gone')
    })

    fireEvent.click(screen.getAllByRole('button', { name: 'Dismiss' })[0]!)

    expect(screen.getAllByRole('alert')).toHaveLength(1)
    expect(screen.getByRole('alert')).toHaveTextContent('gone')
  })
})
