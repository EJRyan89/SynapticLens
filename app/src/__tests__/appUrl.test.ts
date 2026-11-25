// @vitest-environment node
import { describe, it, expect } from 'vitest'
import path from 'node:path'
import { resolveAppUrl } from '../../electron/appUrl.cjs'

// Which page the window treats as the app's own, in plain Node with no Electron — the same testable-seam pattern
// as apiLauncher.test.ts and appPaths.test.ts.
//
// The built page is pinned by its shape rather than by recomputing pathToFileURL here, so the expectation is not
// the code under test written out a second time.

const electronDir = path.resolve('somewhere', 'resources', 'app.asar', 'electron')
const VITE = 'http://127.0.0.1:5210'

function expectBuiltPage(url: string) {
  expect(url).toMatch(/^file:\/\//)
  expect(url.endsWith('/somewhere/resources/app.asar/dist/index.html')).toBe(true)
}

describe('resolveAppUrl', () => {
  it('loads the Vite server named by ELECTRON_RENDERER_URL in development', () => {
    expect(resolveAppUrl({ isPackaged: false, rendererUrl: VITE, electronDir })).toBe(VITE)
  })

  it('loads the built page in development when the variable is unset or empty', () => {
    expectBuiltPage(resolveAppUrl({ isPackaged: false, rendererUrl: undefined, electronDir }))
    expectBuiltPage(resolveAppUrl({ isPackaged: false, rendererUrl: '', electronDir }))
  })

  // The guard itself: the shipped executable never takes its page from the environment, whatever it names.
  it.each([VITE, 'https://example.invalid/', 'file:///elsewhere/index.html'])(
    'ignores ELECTRON_RENDERER_URL=%s once packaged',
    (rendererUrl) => {
      expectBuiltPage(resolveAppUrl({ isPackaged: true, rendererUrl, electronDir }))
    },
  )

  it('loads the built page once packaged with the variable unset', () => {
    expectBuiltPage(resolveAppUrl({ isPackaged: true, rendererUrl: undefined, electronDir }))
  })
})
