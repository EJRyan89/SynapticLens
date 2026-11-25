// @vitest-environment node
import { describe, it, expect, vi } from 'vitest'
import fs from 'node:fs'
import os from 'node:os'
import path from 'node:path'
import { pathToFileURL } from 'node:url'
import windowSecurity from '../../electron/windowSecurity.cjs'

const { webPreferences, lockNavigation, denyPermissions, guardIpc, openDirectory } = windowSecurity

/** A handler as `guardIpc` registers it on `ipcMain` — what the fake registry below records. */
type IpcHandler = Parameters<Parameters<typeof guardIpc>[0]['handle']>[1]

// The preload bridge hands the API token and every IPC handler to whatever page the window shows. These are what
// keep that page the app's own: no navigation away, no new windows, no permissions, and handlers that check who
// is asking. Each is a pure function or takes its Electron object as an argument, so it is tested here in plain
// Node, the same way startupFailure.cjs is.

const indexHtml = path.join(os.tmpdir(), 'sl-app', 'dist', 'index.html')
const PACKAGED = pathToFileURL(indexHtml).href
const DEV = 'http://localhost:5210/'

describe('webPreferences', () => {
  it('writes every isolation setting out, rather than trusting the defaults', () => {
    expect(webPreferences('/app/electron/preload.cjs')).toEqual({
      preload: '/app/electron/preload.cjs',
      contextIsolation: true,
      nodeIntegration: false,
      sandbox: true,
      webSecurity: true,
      webviewTag: false,
    })
  })
})

/** A webContents that records its listeners and window-open handler, so the test can fire them. */
function fakeContents() {
  const listeners: Record<
    string,
    (event: { preventDefault: () => void }, ...args: unknown[]) => void
  > = {}
  let openHandler: ((details: { url: string }) => unknown) | null = null
  return {
    on: vi.fn((name: string, fn: (typeof listeners)[string]) => {
      listeners[name] = fn
    }),
    setWindowOpenHandler: vi.fn((fn: (details: { url: string }) => unknown) => {
      openHandler = fn
    }),
    fire(name: string, ...args: unknown[]) {
      const event = { preventDefault: vi.fn() }
      listeners[name]!(event, ...args)
      return event.preventDefault
    },
    open: (url: string) => openHandler!({ url }),
  }
}

describe('lockNavigation', () => {
  // Which pages count as the app's own: packaged, the one built index.html whatever its hash; in development, the
  // Vite origin and nothing else on the machine.
  it.each([
    [PACKAGED, PACKAGED, true],
    [`${PACKAGED}#settings`, PACKAGED, true],
    [pathToFileURL(path.join(os.tmpdir(), 'evil.html')).href, PACKAGED, false],
    ['https://example.com/', PACKAGED, false],
    ['http://localhost:5210/', DEV, true],
    ['http://localhost:5210/src/main.tsx?t=1', DEV, true],
    ['http://localhost:5211/', DEV, false],
    ['http://127.0.0.1:5210/', DEV, false],
    ['file:///C:/Users/me/Downloads/evil.html', DEV, false],
    ['not a url', PACKAGED, false],
  ])('%s, with the app at %s, allowed: %s', (url, appUrl, allowed) => {
    const contents = fakeContents()
    lockNavigation(contents, appUrl)

    const prevented = contents.fire('will-navigate', { url })
    if (allowed) expect(prevented).not.toHaveBeenCalled()
    else expect(prevented).toHaveBeenCalled()
  })

  it('refuses to leave the app — including the navigation a dropped file starts', () => {
    const contents = fakeContents()
    lockNavigation(contents, PACKAGED)

    for (const event of ['will-navigate', 'will-redirect', 'will-frame-navigate']) {
      expect(
        contents.fire(event, { url: 'file:///C:/Users/me/Downloads/dropped.html' }),
      ).toHaveBeenCalled()
      expect(contents.fire(event, { url: 'https://example.com/' })).toHaveBeenCalled()
    }
  })

  it('lets the app reload itself', () => {
    const contents = fakeContents()
    lockNavigation(contents, DEV)

    expect(contents.fire('will-navigate', { url: 'http://localhost:5210/' })).not.toHaveBeenCalled()
  })

  it('accepts the URL as a bare string too, the shape older events pass it in', () => {
    const contents = fakeContents()
    lockNavigation(contents, PACKAGED)

    expect(contents.fire('will-navigate', 'https://example.com/')).toHaveBeenCalled()
  })

  it('opens no new window, and attaches no webview', () => {
    const contents = fakeContents()
    lockNavigation(contents, PACKAGED)

    expect(contents.open('https://example.com/')).toEqual({ action: 'deny' })
    expect(contents.fire('will-attach-webview')).toHaveBeenCalled()
  })
})

describe('denyPermissions', () => {
  it('refuses every permission request and check — the renderer needs none', () => {
    let request:
      ((wc: unknown, permission: string, callback: (granted: boolean) => void) => void) | null =
      null
    let check: ((...args: unknown[]) => boolean) | null = null
    denyPermissions({
      setPermissionRequestHandler: (fn: typeof request) => (request = fn),
      setPermissionCheckHandler: (fn: typeof check) => (check = fn),
    })

    const callback = vi.fn()
    request!(null, 'media', callback)
    expect(callback).toHaveBeenCalledWith(false)
    expect(check!(null, 'clipboard-read')).toBe(false)
  })
})

describe('guardIpc', () => {
  const mainFrame = { url: PACKAGED }
  const fromMain = { sender: { mainFrame }, senderFrame: mainFrame }
  const fromSubFrame = { sender: { mainFrame }, senderFrame: { url: PACKAGED } }
  const fromElsewhere = {
    sender: { mainFrame: { url: 'https://example.com/' } },
    senderFrame: { url: 'https://example.com/' },
  }

  it('trusts only the main frame, on the app — not a sub-frame, not another page, not a frame gone', async () => {
    const handlers: Record<string, IpcHandler> = {}
    const ipc = guardIpc(
      {
        handle: (channel: string, fn: IpcHandler) => (handlers[channel] = fn),
        on: vi.fn(),
      },
      () => PACKAGED,
    )
    ipc.handle('ping', () => 'pong')

    expect(await handlers['ping']!(fromMain)).toBe('pong')
    for (const foreign of [
      fromSubFrame,
      fromElsewhere,
      { sender: { mainFrame }, senderFrame: null },
    ]) {
      await expect(async () => handlers['ping']!(foreign)).rejects.toThrow(/not from the app/)
    }
  })

  it('runs a handler for the app, and refuses everyone else', async () => {
    const handlers: Record<string, IpcHandler> = {}
    const ipc = guardIpc(
      {
        handle: (channel: string, fn: IpcHandler) => (handlers[channel] = fn),
        on: vi.fn(),
      },
      () => PACKAGED,
    )
    const work = vi.fn(() => 'token')
    ipc.handle('api-token', work)

    expect(await handlers['api-token']!(fromMain)).toBe('token')
    await expect(async () => handlers['api-token']!(fromElsewhere)).rejects.toThrow(
      /not from the app/,
    )
    expect(work).toHaveBeenCalledTimes(1)
  })

  it('answers a synchronous request from elsewhere with nothing', () => {
    let listener: ((event: { returnValue?: unknown }) => void) | null = null
    const ipc = guardIpc(
      { handle: vi.fn(), on: (_channel: string, fn: typeof listener) => (listener = fn) },
      () => PACKAGED,
    )
    ipc.on('settings:get-sync', (event: { returnValue?: unknown }) => {
      event.returnValue = { secret: true }
    })

    const foreign: typeof fromElsewhere & { returnValue?: unknown } = { ...fromElsewhere }
    listener!(foreign)
    expect(foreign.returnValue).toBeNull()

    // A shallow copy, so the frame the message came from is still the very object the window calls its main frame.
    const own: typeof fromMain & { returnValue?: unknown } = { ...fromMain }
    listener!(own)
    expect(own.returnValue).toEqual({ secret: true })
  })
})

describe('openDirectory', () => {
  const shell = { openPath: vi.fn(async () => '') }

  it('opens a folder', async () => {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'sl-open-'))
    try {
      expect(await openDirectory(shell, fs, dir)).toBe('')
      expect(shell.openPath).toHaveBeenCalledWith(dir)
    } finally {
      fs.rmSync(dir, { recursive: true, force: true })
    }
  })

  it('refuses a file, because opening a file can run it', async () => {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'sl-open-'))
    const file = path.join(dir, 'payload.exe')
    fs.writeFileSync(file, 'MZ')
    shell.openPath.mockClear()
    try {
      expect(await openDirectory(shell, fs, file)).toMatch(/not a folder/i)
      expect(shell.openPath).not.toHaveBeenCalled()
    } finally {
      fs.rmSync(dir, { recursive: true, force: true })
    }
  })

  it('says so for a folder that is not there', async () => {
    shell.openPath.mockClear()
    expect(await openDirectory(shell, fs, path.join(os.tmpdir(), 'sl-no-such-folder'))).toMatch(
      /does not exist/i,
    )
    expect(shell.openPath).not.toHaveBeenCalled()
  })
})
