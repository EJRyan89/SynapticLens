import fs from 'node:fs'
import os from 'node:os'
import path from 'node:path'
import { test as base, type ElectronApplication, type Page } from '@playwright/test'
import { _electron as electron } from 'playwright'
import { FIXTURE_FILE_NAME, FIXTURE_HL7 } from './messages.js'
import { createSmokeCertificates, type SmokeCertificates } from './certificates.js'
import { resolveAppPaths } from '../../electron/appPaths.cjs'

const APP_ROOT = path.resolve(import.meta.dirname, '..', '..')

/**
 * The artefact under test: the packaged app, not a dev tree.
 *
 * electron-builder names the unpacked directory and the executable per platform, and both halves differ — so
 * this is looked up per platform rather than written out once. The Linux executable name is pinned by
 * `executableName` in `package.json` rather than inferred from `productName`, so the two agree by declaration;
 * on macOS the executable sits inside the bundle, and the directory is named for the one arch `build.mac` pins.
 * These are the paths `scripts/package.ps1` asserts after packaging. An unlisted platform throws rather than
 * falling through to another platform's path, which would fail as "no packaged app" and point at packaging.
 */
const PACKAGED_EXES: Partial<Record<NodeJS.Platform, string>> = {
  win32: path.join(APP_ROOT, 'release', 'win-unpacked', 'SynapticLens.exe'),
  linux: path.join(APP_ROOT, 'release', 'linux-unpacked', 'synapticlens'),
  darwin: path.join(
    APP_ROOT,
    'release',
    'mac-arm64',
    'SynapticLens.app',
    'Contents',
    'MacOS',
    'SynapticLens',
  ),
}

function packagedExe(): string {
  const exe = PACKAGED_EXES[process.platform]
  if (!exe) {
    throw new Error(`The smoke suite has no packaged-app path for platform ${process.platform}.`)
  }
  return exe
}

/** One running launch of the app: its process and its one window. */
export interface Instance {
  readonly electronApp: ElectronApplication
  readonly window: Page
}

export interface SmokeApp {
  /** The first launch. After a `relaunch` it is closed, and the instance `relaunch` returned is the live one. */
  readonly electronApp: ElectronApplication
  readonly window: Page
  /** The isolated message-library folder, already holding the seeded fixture. */
  readonly libraryDir: string
  /**
   * Certificates for the TLS flows: one the app will present, and a client pair held only in memory for a peer
   * to present under mTLS.
   *
   * Where the app's certificate *lives* is the platform's business — the OS store on Windows, a PEM file in the
   * isolated config directory elsewhere — which is why `SmokeCertificates` carries `install` and `dispose`
   * rather than a thumbprint.
   *
   * Shared across the whole worker rather than made per test. Every test still gets them, so the lifecycle
   * stays single and unconditional — but the expensive half, the Windows store write, is paid once per worker
   * instead of once per test, which was nearly half the suite.
   */
  readonly certificates: SmokeCertificates
  /**
   * Quit the app and start it again on the same isolated profile, as a user closing and reopening it would.
   *
   * Resolves once the new window has loaded its document, **not** once the landing page is up: a restored tab
   * replaces the landing page, so waiting for it would fail the very flow this exists for. A caller waits for
   * what it expects to see.
   */
  readonly relaunch: () => Promise<Instance>
}

/**
 * A launched, fully isolated instance of the packaged app.
 *
 * Isolation comes from the product's own config directory, which each platform resolves differently — see the
 * comment at the launch below. A fresh temp directory gives each test its own `settings.json` (seeded with the
 * suite's conformance target and nothing else — see below), `session.json`, message library and certificate
 * directory, and `common.restoreTabsOnLaunch` defaults off so the app opens on the landing page every time.
 *
 * It also means **no native file dialog is ever opened**: `main.cjs` defaults the library folder to
 * `<configDir>/messages`, so seeding the fixture there makes it appear in the library panel on its own.
 *
 * Worker-scoped, so the app's certificate is minted once per worker rather than once per test. The teardown
 * below is tidiness only — a killed process runs no `finally` at any scope, which is why
 * `createSmokeCertificates` reaps expired leavings *before* it creates on Windows.
 *
 * **What makes `workers > 1` safe on Windows is `certificateLock.ts`, not the per-worker subject.** A distinct
 * subject stops two workers selecting or sweeping each other's certificate; only the lock stops them writing
 * the store at the same moment. Off Windows there is no shared store to contend for — each worker's certificate
 * is a file under its own test's config directory — so the lock is not in that path at all.
 */
export const test = base.extend<
  { app: SmokeApp; appEnv: Record<string, string> },
  { certificates: SmokeCertificates }
>({
  // Environment a test sets for the app on purpose, through `test.use`, over the deliberate launch environment
  // below. An option rather than a read of the developer's shell, so what a test launches with is what it says.
  appEnv: [{}, { option: true }],
  certificates: [
    async ({}, use) => {
      const certificates = await createSmokeCertificates()
      try {
        await use(certificates)
      } finally {
        // What disposal *means* is the platform's business, not this fixture's: on Windows it removes this run's
        // certificate from the store by thumbprint, never by subject match, since another run may hold one of
        // its own; elsewhere there is nothing outside the isolation to undo. Awaited either way, because the
        // Windows path takes the store lock and shells out — an un-awaited teardown would release the worker
        // while a store write was still in flight.
        await certificates.dispose()
      }
    },
    { scope: 'worker' },
  ],
  // Playwright reads a fixture's dependencies out of this destructuring pattern, so what is named here is
  // load-bearing: `certificates` is declared as a dependency precisely so Playwright builds it first, which is
  // what puts the certificate in the store before the app launches (see below).
  app: async ({ certificates, appEnv }, use, testInfo) => {
    const executablePath = packagedExe()
    if (!fs.existsSync(executablePath)) {
      throw new Error(
        `No packaged app at ${executablePath}. Run \`pwsh -File scripts/check.ps1 -Group smoke\`, which packages first.`,
      )
    }

    const isolationRoot = fs.mkdtempSync(path.join(os.tmpdir(), 'synapticlens-smoke-'))

    // **Each platform resolves its config directory differently, so isolation has to follow suit.**
    // `main.cjs` reads `%LOCALAPPDATA%\SynapticLens` on Windows and `app.getPath('userData')` everywhere else —
    // so setting LOCALAPPDATA isolates nothing off Windows, and every test would have shared the developer's
    // real config directory. `--user-data-dir` is the knob `getPath('userData')` actually reads, which is why
    // it is an Electron argument rather than another environment variable.
    //
    // **Asked of the product rather than restated here.** Both values are the isolation root because that is
    // what the launch below makes true — LOCALAPPDATA is set to it, and `--user-data-dir` points at it — so
    // this returns exactly the directories the app under test will use. Copying the rule instead is what made
    // it possible for the fixture to isolate somewhere the app had stopped reading.
    const windows = process.platform === 'win32'
    const { configDir, libraryDir, certificatesDir } = resolveAppPaths({
      isWindows: windows,
      localAppData: isolationRoot,
      userData: isolationRoot,
    })

    fs.mkdirSync(libraryDir, { recursive: true })
    fs.writeFileSync(path.join(libraryDir, FIXTURE_FILE_NAME), FIXTURE_HL7, 'utf8')

    // **The suite names its own conformance target rather than inheriting the product's default.** The default is
    // IHE PCD DEC, whose common layer requires MSH-15/16 — which the fixture ADT, and the independent peers
    // answering in original mode, do not carry. These flows are about transport and the screens around it, not
    // the default, so a default change must not turn them red; the default itself is pinned by unit tests.
    //
    // The library path rides along because electron-store merges its defaults *shallowly*: an `hl7` key here
    // replaces the seeded `hl7` subtree whole, and the renderer's own defaults leave the path empty.
    fs.writeFileSync(
      path.join(configDir, 'settings.json'),
      JSON.stringify({
        version: 1,
        hl7: {
          standard: { version: 'V26', profiles: [{ profileId: 'iti-common' }] },
          simulator: { libraryPath: libraryDir },
        },
      }),
      'utf8',
    )

    // Minting is worker-scoped because on Windows it is the expensive part; *placement* is per-test because the
    // directory is. `install` is a no-op on Windows, where creating the certificate already stored it.
    await certificates.install(certificatesDir)

    // The certificate must already be installed by now: `TransportConfigForm` fetches the list once — the
    // first time "encrypted" is ticked — and caches it, so one installed after launch would never reach the
    // dropdown. Depending on the worker fixture above is what orders that correctly.

    // Captured unconditionally: when this suite fails on a machine nobody is watching, the app's own output is
    // the only diagnosis available, and a red run with no log is a red run that gets ignored. One log across
    // launches, so a relaunch's output follows the first's rather than replacing it.
    const log: string[] = []

    // The developer's shell is inherited — the app needs its PATH and the rest — except the one variable a
    // development run exports to choose the page: a test that wants it says so through `appEnv`.
    const launchEnv: Record<string, string> = { ...process.env, LOCALAPPDATA: isolationRoot }
    delete launchEnv.ELECTRON_RENDERER_URL
    Object.assign(launchEnv, appEnv)

    // One launch of the app on the isolation root. A relaunch is this again over the same root, which is what
    // makes it a restart of the same installation rather than a second one.
    const launchApp = async (): Promise<Instance> => {
      const electronApp = await electron.launch({
        executablePath,
        args: [
          // No GPU on a CI runner; Chromium falls back to SwiftShader without it but logs noisily first.
          '--disable-gpu',
          // Off Windows this is what isolates the config directory — see above.
          ...(windows ? [] : [`--user-data-dir=${isolationRoot}`]),
          // Electron's sandbox needs a setuid helper or unprivileged user namespaces, and headless CI images vary
          // in providing either. Windows needs none of this.
          ...(windows ? [] : ['--no-sandbox']),
        ],
        env: launchEnv,
      })
      const proc = electronApp.process()
      proc.stdout?.on('data', (chunk: Buffer) => log.push(chunk.toString()))
      proc.stderr?.on('data', (chunk: Buffer) => log.push(`[stderr] ${chunk.toString()}`))
      return { electronApp, window: await electronApp.firstWindow() }
    }

    let current = await launchApp()
    await current.window.getByTestId('landing-grid').waitFor()

    const relaunch = async (): Promise<Instance> => {
      // `close` quits the application the way a user's quit does, so `before-quit` runs — which is the path the
      // main process flushes pending writes on. Killing the process would skip it and test nothing.
      await current.electronApp.close()
      current = await launchApp()
      // Not the landing page: a restored tab replaces it, which is what a caller of this is likely to be checking.
      await current.window.waitForLoadState('domcontentloaded')
      return current
    }

    try {
      await use({
        electronApp: current.electronApp,
        window: current.window,
        libraryDir,
        certificates,
        relaunch,
      })
    } finally {
      await testInfo.attach('app-log', { body: log.join(''), contentType: 'text/plain' })
      await current.electronApp.close()
      fs.rmSync(isolationRoot, { recursive: true, force: true })
    }
  },
})

export { expect } from '@playwright/test'
