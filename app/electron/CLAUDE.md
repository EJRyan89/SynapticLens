# app/electron — the Electron main process and its wiring to the API

_**Loads on top of the repository root `CLAUDE.md`, which stays authoritative** for anything spanning more than
this tree. Present tense, same three rules: history is `git log`, a dated decision is `docs/adr/`, rationale for a
design is `docs/reference/design.md`._

This tree is the seam between the renderer and the backend: spawning the API, reading its handshake,
and the bridge and settings store the renderer consumes.

## Frontend ↔ backend wiring

- Electron `electron/main.cjs` spawns the API (via `electron/apiLauncher.cjs`: the apphost `SynapticLens.Api.exe` — preferred in dev over `dotnet …/SynapticLens.Api.dll` so the process is uniquely named for a `processName` debugger attach; bundled exe when packaged), parses its `SYNAPTICLENS_TOKEN <token>` and `SYNAPTICLENS_LISTENING <port>` stdout lines, and exposes both via `preload.cjs`. `app/src/api/http.ts` resolves the base URL from that port (or `VITE_API_PORT` in a browser fallback).
- **Every API request carries a per-launch token, and that is the API's only real control** — loopback keeps the network out but not a browser on the same machine, which can scan ports. `ApiToken` mints 32 bytes per process and `ApiTokenMiddleware` refuses anything without them, **registered after `UseCors` and before the endpoints**: a CORS preflight carries no `Authorization` header by design, so checking ahead of CORS refuses every preflight and the renderer cannot reach its own backend. The token is read from `Authorization: Bearer` **or `access_token` in the query string** — SignalR's WebSocket cannot set headers, and a WebSocket is not subject to CORS at all, so that fallback is the hub's only protection. CORS and `AllowedHosts` are tightened behind it and are explicitly *not* the control (`null` origin cannot be made exclusive; DNS rebinding bypasses CORS entirely). The threat model is in `docs/reference/design.md` (*Security model*).
- **The stdout handshake has an ordering contract: the port line is last.** `main.cjs` resolves its startup promise the moment it matches the port, so a line printed after it may never be read. A new handshake line goes above, never below — and `main.cjs` accumulates stdout rather than matching per chunk, because a `data` event is a slice of the pipe, not a line.
  **stdin is the parent-death channel, the other half of that contract:** the API reads its stdin after the
  handshake and stops when it ends, which is how a main process that dies without running `before-quit` — a crash,
  Task Manager, `app.exit` — still takes the API along, because the operating system closes the dead process's end
  of the pipe. So the spawn must leave stdin a pipe (never `'ignore'`), and nothing may end it short of meaning
  "stop".
- The `preload.cjs` `synapticLens` bridge also exposes the settings/session surface: `getSettingsSync()` (synchronous, for first-paint theme), `saveSettings(partial)`, `getSession()`/`saveSession(layout)`/`clearSession()`, `pickDirectory(defaultPath)` (native folder picker), `pickSaveFile(defaultPath)` (native Save dialog for a file the app is about to write, such as a receiver's capture — it returns the chosen path and writes nothing), `pickOpenFile()` (native Open dialog for a file to import as a source — it returns the chosen path and reads nothing), and `saveThemeFile(suggestedName, contents)`/`openThemeFile()` (native Save/Open dialogs for theme files, in `electron/themeFiles.cjs`). **The renderer never sends a path to a file handler** — only contents and a suggested name, which is reduced to a bare file name — and the handler takes `dialog`/`fs` as arguments so it is tested in plain Node; parsing a theme stays in the renderer. Backed by **`electron-store`** — two stores (`settings.json` + `session.json`) built in `electron/settingsStore.cjs` via `createStores({ cwd, libraryPath })` (unit-tested in plain Node through the required `cwd` option) under `%LOCALAPPDATA%\SynapticLens` (Windows) or `app.getPath('userData')` elsewhere. electron-store is ESM, so it's loaded via dynamic `import()` in the CJS main during `app.whenReady()`; `main.cjs` seeds in-memory copies for the synchronous `settings:get-sync` first-paint read and debounces writes. **A file a store cannot use is kept aside, never replaced**: an unparsable one, one that breaks the schema, and one stamped with another `version` are renamed to `<name>.json.corrupt-<timestamp>`, the store starts from defaults, and `createStores` returns what it set aside as `setAside`, which `main.cjs` answers over `persist:read-failures` (`getReadFailures()` on the bridge) for the window to pull on mount. The schema is built from the defaults' shape (types only, so a partial file is accepted) with `version` pinned, which is also what makes the stamp checked on read and what refuses a wrongly shaped `settings:set`. Any other failure to open a store is rethrown to `startupFailure.cjs`.
- **A startup that throws says so and quits** — `electron/startupFailure.cjs`, on the `whenReady` chain's
  `.catch`. The settings stores are awaited before any window exists and electron-store rethrows anything about
  its folder, so without it a locked or unwritable config folder leaves a process with nothing on screen. The
  message is English because the language is a setting, and the catch stops the API itself because `app.exit`
  skips `before-quit`. An API that fails to start is different: its own catch still opens the window.
- **The API's lifecycle is one state the window is told about** — `electron/apiLifecycle.cjs`: `starting`,
  `running`, `failed` (no port in time, a spawn error, an exit before the handshake) and `exited` (after starting,
  unasked). `main.cjs` pushes each state over `api-state` and answers `api-state` invokes, so a window that loads
  late still hears it; the renderer's status banner says it and offers `app:relaunch` (`app.relaunch()` then
  `quit`, never `exit`, so `before-quit` still stops the API). **Stop the API through `api.stop()`**, never by
  killing the child directly — that is what marks an exit as asked-for, and anything else shows the user a crash
  banner on their way out. The handshake parsing lives there, under the same stdout ordering contract. **The
  token never rides in a state**; it has its own channel.
- **A settings or session write that fails on disk is reported over `persist-failed`** — `electron/debouncedSave.cjs`.
  The renderer's save resolves as soon as `main.cjs` holds the value in memory, and the write happens later from a
  timer, so this is the only road such a failure has to the window — and a throw from a main-process timer is
  caught by nothing. **A change still inside that timer's window is written by `flush()` in `before-quit`**, ahead
  of `api.stop()`; `debounceSave` returns `{ schedule, flush }`, and a handler calls `schedule()`.
- **The window shows the app's own page and nothing else, and the main process answers only that page** —
  `electron/windowSecurity.cjs`; `docs/reference/design.md` (*Security model*) has why. The preload bridge belongs to whatever page the window shows, so:
  **register a new IPC handler with `ipc.handle`/`ipc.on`, never `ipcMain` directly** (the wrapper checks the
  sender is the top frame on the app's page; lint refuses the direct form); navigation, new windows and webviews are refused, so **anything that
  opens something outside the app goes through the main process, never a link in the page**; permissions are
  refused; `webPreferences` are written out; and `shell:open-path` opens folders only, because `shell.openPath` on
  a program runs it. **What counts as the app's page is `electron/appUrl.cjs`**, and `ELECTRON_RENDERER_URL` (the
  Vite server, from `npm start`) is read only when `app.isPackaged` is false — the environment is not a way into
  the shipped binary, for the fuses' reason (`design.md`, *Security model*).
- **The packaged executable carries a fuse policy, read back after every build** — `build.electronFuses` in
  `package.json` flips them and `scripts/lib/fusePolicy.mjs` is the independent statement `verify-fuses.mjs`
  checks the binary against (from `package.ps1`). An Electron upgrade that adds a fuse fails packaging until it is
  decided there. **`EnableNodeCliInspectArguments` stays on because the smoke suite drives the packaged app
  through the inspector**, `GrantFileProtocolExtraPrivileges` because the page loads module scripts over
  `file://`, and `WasmTrapHandlers` as Electron's default. **The check walks the binary's wire as well as the
  library's names**, so a fuse `@electron/fuses` does not name yet fails packaging too.
- **The types are the JSDoc, and `npm run typecheck` checks them against the code.** `app/tsconfig.electron.json`
  runs `checkJs` under `strict` over `electron/**/*.cjs`; there is no hand-written declaration file beside any
  module, because one is checked against nothing. A test importing a module gets the JSDoc's types through the
  renderer tsconfig's `allowJs`. Three conventions hold it together:
  - **An Electron object a function takes is typed by the members it reads** — a `@typedef` in that module, as
    `windowSecurity.cjs` and `themeFiles.cjs` do — so a test can pass a fake, and `main.cjs` passing the real
    object is what checks the shape against Electron's own types. Typing the parameter as Electron's class would
    refuse every fake.
  - **The preload object `@satisfies` the renderer's `SynapticLensBridge`** (`app/src/global.d.ts`), so a member
    missing, extra or of another shape fails typecheck, and `preloadBridge.test.ts` holds what is actually exposed
    at runtime to the same key list. A new bridge member goes in both files and the test's list.
  - **The API's states are the renderer's `ApiState`** (`app/src/workspace/apiState.ts`), which
    `apiLifecycle.cjs` imports as a type, so the two halves of `api-state` share one declaration.
- **No empty catch here either.** `SILENT_CATCH` in `app/eslint.config.js` applies to `electron/**/*.cjs`; a
  best-effort step logs what it gave up on.
- **Machine-dependent setting defaults** (paths) are resolved in `main.cjs` before load — the renderer can't know `%LOCALAPPDATA%`. It deep-merges the resolved value into the defaults (e.g. `hl7.simulator.libraryPath` → `<configDir>/messages`, also `mkdir`-ed at startup), so a saved user override still wins. In the renderer/dev fallback such defaults are `''`.
