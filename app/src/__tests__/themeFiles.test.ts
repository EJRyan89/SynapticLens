// @vitest-environment node
import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest'
import fs from 'node:fs'
import os from 'node:os'
import path from 'node:path'
import {
  MAX_THEME_FILE_BYTES,
  openThemeFile,
  safeThemeFileName,
  saveThemeFile,
} from '../../electron/themeFiles.cjs'

// The main process's half of theme export and import, in plain Node — the same testable-seam pattern as
// settingsStore.test.ts and apiLauncher.test.ts. Electron's `dialog` is a fake here, because the native dialog is
// OS UI nothing can drive; what is under test is everything around it: that the path comes only from the dialog,
// that a suggested name cannot steer it, and that an oversized file is refused before it is read.

let dir: string
beforeEach(() => {
  dir = fs.mkdtempSync(path.join(os.tmpdir(), 'sl-theme-files-'))
})
afterEach(() => {
  fs.rmSync(dir, { recursive: true, force: true })
})

/** A dialog that answers the save prompt with `filePath`, or cancels when it is null, and records what it was asked. */
function saveDialog(filePath: string | null) {
  return {
    showSaveDialog: vi.fn(async () => ({
      canceled: filePath === null,
      filePath: filePath ?? undefined,
    })),
    showOpenDialog: vi.fn(),
  }
}

function openDialog(filePath: string | null) {
  return {
    showSaveDialog: vi.fn(),
    showOpenDialog: vi.fn(async () => ({
      canceled: filePath === null,
      filePaths: filePath === null ? [] : [filePath],
    })),
  }
}

describe('a safe file name from a theme name', () => {
  it.each([
    ['Night shift', 'Night shift.json'],
    ['../x', 'x.json'],
    ['a/b\\c', 'abc.json'],
    [`bell${String.fromCharCode(7)}tab${String.fromCharCode(0)}nul`, 'belltabnul.json'],
    ['report.json', 'report.json'],
    ['  trailing dots.. ', 'trailing dots.json'],
  ])('turns %j into %j', (name, expected) => {
    expect(safeThemeFileName(name)).toBe(expected)
  })

  it.each(['', '   ', '<>:"|?*', 'con<>:"|?*', 'NUL', 'com1'])(
    'falls back to the default name for %j, which is empty or a Windows device name',
    (name) => {
      expect(safeThemeFileName(name)).toBe('synapticlens-theme.json')
    },
  )

  it('caps the length of a very long name', () => {
    expect(safeThemeFileName('x'.repeat(500)).length).toBeLessThanOrEqual(85)
  })
})

describe('saving a theme file', () => {
  it('writes the contents to the path the dialog returned', async () => {
    const target = path.join(dir, 'chosen.json')
    const dialog = saveDialog(target)

    const result = await saveThemeFile({
      dialog,
      fs,
      window: null,
      defaultDir: dir,
      suggestedName: 'Night shift',
      contents: '{"synapticLensTheme":1}',
    })

    expect(result).toEqual({ saved: true })
    expect(fs.readFileSync(target, 'utf8')).toBe('{"synapticLensTheme":1}')
  })

  it('offers the safe name inside the default folder, and nothing the renderer could steer', async () => {
    const dialog = saveDialog(null)

    await saveThemeFile({
      dialog,
      fs,
      window: null,
      defaultDir: dir,
      suggestedName: '../../escape',
      contents: '{}',
    })

    const [options] = dialog.showSaveDialog.mock.calls[0] as unknown as [{ defaultPath: string }]
    expect(options.defaultPath).toBe(path.join(dir, 'escape.json'))
  })

  it('writes nothing when the dialog is cancelled', async () => {
    const dialog = saveDialog(null)

    const result = await saveThemeFile({
      dialog,
      fs,
      window: null,
      defaultDir: dir,
      suggestedName: 'x',
      contents: '{}',
    })

    expect(result).toEqual({ saved: false })
    expect(fs.readdirSync(dir)).toEqual([])
  })

  it('refuses contents that are not a string or are larger than any theme, before asking where', async () => {
    for (const contents of [42, 'x'.repeat(MAX_THEME_FILE_BYTES + 1)]) {
      const dialog = saveDialog(path.join(dir, 'never.json'))

      await expect(
        saveThemeFile({
          dialog,
          fs,
          window: null,
          defaultDir: dir,
          suggestedName: 'x',
          contents,
        }),
      ).rejects.toThrow()
      expect(dialog.showSaveDialog).not.toHaveBeenCalled()
    }
  })
})

describe('opening a theme file', () => {
  it('returns the text and the base name of the chosen file', async () => {
    const source = path.join(dir, 'Night shift.json')
    fs.writeFileSync(source, '{"base":"dark"}')

    const result = await openThemeFile({ dialog: openDialog(source), fs, window: null })

    expect(result).toEqual({ fileName: 'Night shift.json', text: '{"base":"dark"}' })
  })

  it('returns null when the dialog is cancelled', async () => {
    expect(await openThemeFile({ dialog: openDialog(null), fs, window: null })).toBeNull()
  })

  it('refuses an oversized file without reading it', async () => {
    // The file is untrusted and a real theme is under 2 KiB, so a large one is refused on its size alone rather
    // than read into memory and handed to the renderer to discover.
    const source = path.join(dir, 'huge.json')
    fs.writeFileSync(source, 'x'.repeat(MAX_THEME_FILE_BYTES + 1))
    const readFile = vi.fn((file: string, encoding: 'utf8') => fs.promises.readFile(file, encoding))
    const spiedFs = { promises: { ...fs.promises, readFile } }

    await expect(
      openThemeFile({ dialog: openDialog(source), fs: spiedFs, window: null }),
    ).rejects.toThrow()
    expect(readFile).not.toHaveBeenCalled()
  })
})
