// @vitest-environment node
import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest'
import fs from 'node:fs'
import os from 'node:os'
import path from 'node:path'
import store from '../../electron/settingsStore.cjs'
import startupFailure from '../../electron/startupFailure.cjs'

const { reportStartupFailure } = startupFailure

let dir: string
beforeEach(() => {
  dir = fs.mkdtempSync(path.join(os.tmpdir(), 'sl-startup-'))
})
afterEach(() => {
  fs.rmSync(dir, { recursive: true, force: true })
})

/** Reports `error` against fakes, returning what the user would have seen and what the app did. */
function report(error: unknown, configDir = '/cfg') {
  const dialog = { showErrorBox: vi.fn() }
  const app = { exit: vi.fn() }
  const log = vi.fn()
  reportStartupFailure({ dialog, app, log, error, configDir })
  return { dialog, app, log }
}

describe('a settings store that cannot be opened', () => {
  // The branch main.cjs guards is real rather than assumed: electron-store resets an unreadable *file* but
  // rethrows anything about the *folder*, so a config folder that is really a file stops startup.
  it('rejects rather than falling back to defaults', async () => {
    const notAFolder = path.join(dir, 'SynapticLens')
    fs.writeFileSync(notAFolder, 'a file where the settings folder belongs')

    await expect(store.createStores({ cwd: notAFolder })).rejects.toThrow()
  })
})

describe('reportStartupFailure', () => {
  it('shows one error box naming what failed and where the settings live', () => {
    const { dialog } = report(new Error('EACCES: permission denied'), 'C:\\cfg')

    expect(dialog.showErrorBox).toHaveBeenCalledTimes(1)
    const [title, detail] = dialog.showErrorBox.mock.calls[0] as [string, string]
    expect(title).toBe('SynapticLens could not start')
    expect(detail).toContain('EACCES: permission denied')
    expect(detail).toContain('C:\\cfg')
  })

  it('reports a thrown value that is not an Error', () => {
    const { dialog } = report('disk on fire')

    expect(dialog.showErrorBox).toHaveBeenCalledWith(
      'SynapticLens could not start',
      expect.stringContaining('disk on fire'),
    )
  })

  it('logs the failure and exits with a failure code', () => {
    const { app, log } = report(new Error('EBUSY'))

    expect(log).toHaveBeenCalled()
    expect(app.exit).toHaveBeenCalledWith(1)
  })
})
