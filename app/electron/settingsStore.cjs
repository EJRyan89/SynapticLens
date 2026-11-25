// Settings + session persistence for the Electron main process, built on electron-store.
//
// Kept as a thin CommonJS module with no *static* Electron dependency so the store construction stays
// unit-testable in plain Node via the `cwd` option. electron-store is ESM-only, so it's brought in with a
// dynamic import inside createStores() — this file and main.cjs remain CommonJS.
//
// Layout mirrors the product hierarchy: app-wide `common`, then module `hl7`, then subcomponents.
// SETTINGS_DEFAULTS is a hand-written copy of DEFAULT_SETTINGS in app/src/settings/settingsDefaults.ts, and
// app/src/__tests__/settingsDefaultsParity.test.ts fails the build if the two differ in any key or value.

const fs = require('node:fs')
const path = require('node:path')

// Default transport/connection settings. Must match `defaultTransport` in app/src/shared/transportDefaults.ts.
const SIMULATOR_CONNECTION = {
  protocol: 'Tcp',
  role: 'Client',
  host: '127.0.0.1',
  port: 8000,
  httpPath: '/hl7',
  framing: 'Mllp',
  encrypted: false,
  serverCertificateId: null,
  expectedServerThumbprint: null,
  clientCertificateId: null,
  requireClientCert: false,
  expectedClientThumbprint: null,
  validateServerCertificate: true,
}
// Receiver defaults to listening (Server) on the same port.
const RECEIVER_CONNECTION = { ...SIMULATOR_CONNECTION, role: 'Server', host: '', port: 8000 }

// Default visible feed columns per domain, in order. Literals (this file is CommonJS and can't import the
// renderer's .tsx column registries) — must match DEFAULT_SENT_COLUMN_IDS in app/src/simulator/liveStreamColumns.tsx
// and DEFAULT_RECEIVED_COLUMN_IDS in app/src/receiver/receivedStreamColumns.tsx.
// These are the *visible* defaults, not every column that exists: 'messageTime' and 'receiver' are registered
// in both registries but opt out with defaultVisible: false, so their absence here is deliberate.
const SIMULATOR_FEED_COLUMNS = ['time', 'sender', 'controlId', 'type', 'bytes', 'ack']
const RECEIVER_FEED_COLUMNS = ['time', 'sender', 'controlId', 'type', 'bytes', 'ack']

// Default feed retention policy (bound the live-feed buffers). Literal — must match DEFAULT_FEED_BUFFER in
// app/src/shared/feedBuffer.ts. `messages: 1000` equals the render cap, so buffers are bounded with no visible
// change. Both feeds start from the same policy; the UI edits them independently.
const FEED_BUFFER = { mode: 'messages', messages: 1000, minutes: 10, megabytes: 5 }

// Stamped into every settings file so a future change has something to key on. There is deliberately **no
// migration machinery**: nothing has been released, so there are no persisted files in the wild to upgrade, and
// migration steps written for installs that do not exist are untestable guesses that accumulate. The first real
// migration bumps this and adds the step it actually needs. Matches SETTINGS_VERSION in
// app/src/settings/settingsDefaults.ts.
const SETTINGS_VERSION = 1

// IHE PCD DEC, the profile the default conformance target applies (backend Hl7Standard.Default). It brings the
// PCD common layer with it.
const DEFAULT_TARGET_PROFILE = 'pcd-dec'

const SETTINGS_DEFAULTS = {
  version: SETTINGS_VERSION,
  // app-wide. `customThemes` are the user's own palettes, each a patch over a built-in base, and
  // `activeCustomThemeId` the one 'custom' paints — kept whether or not `theme` is 'custom', so switching away and
  // back discards nothing. One unnamed palette to start: a default name could not be translated.
  common: {
    theme: 'system',
    customThemes: [{ id: 'default', name: '', base: 'dark', overrides: {} }],
    activeCustomThemeId: 'default',
    language: 'en',
    restoreTabsOnLaunch: false,
    persistFeedSplit: false,
    // What the landing page shows when no workspace is open — LandingLayout in app/src/settings/settingsContext.ts.
    landing: { layout: 'cardsAndRecent' },
  },
  hl7: {
    // Conformance target: the base HL7 version + the IHE profiles applied over it. v2.6 is the default because
    // the IHE PCD device profiles (DEC/ACM) are built on it. Matches DEFAULT_HL7_STANDARD in settingsContext.ts.
    standard: { version: 'V26', profiles: [{ profileId: DEFAULT_TARGET_PROFILE }] },
    fieldPathNotation: 'dot', // how field positions display: 'dot' (MSH.7) or 'dash' (MSH-7)
    // Feeds show the patient identifier in full unless asked otherwise. The column is opt-in, so nothing
    // appears unrequested — and once requested, the honest default is the value the tool actually holds.
    patientIdDisplay: 'full',
    validator: { applyClaimedTarget: false },
    // libraryPath: folder of reusable HL7 messages/streams. Empty here = "use the machine default";
    // createStores fills it (the renderer can't know %LOCALAPPDATA%). A user override persists and wins.
    simulator: {
      libraryPath: '',
      connection: SIMULATOR_CONNECTION,
      feedColumns: SIMULATOR_FEED_COLUMNS,
      feedBuffer: { ...FEED_BUFFER },
    },
    receiver: {
      connection: RECEIVER_CONNECTION,
      feedColumns: RECEIVER_FEED_COLUMNS,
      feedBuffer: { ...FEED_BUFFER },
    },
  },
}

const SESSION_DEFAULTS = { version: 1, tabs: [], activeIndex: -1, counters: {} }

/**
 * The JSON schema a store holds its file to, derived from the defaults it seeds: the same shape at every level,
 * so a new default is covered the moment it is written rather than when someone remembers a second list.
 *
 * Types only — **no `required` and no `additionalProperties: false`**. electron-store merges its defaults over
 * the file shallowly, and a partial file is legitimate (a hand-seeded profile, one written before a key
 * existed); a schema demanding every key would keep each of those aside. A `null` default says nothing about the
 * type it stands in for (a certificate id is null until chosen), so it constrains nothing.
 *
 * @typedef {{ type?: string, items?: JsonSchema, properties?: Record<string, JsonSchema>, const?: unknown }} JsonSchema
 *
 * @param {unknown} value
 * @returns {JsonSchema}
 */
function schemaOf(value) {
  if (value === null) return {}
  if (Array.isArray(value)) {
    return value.length ? { type: 'array', items: schemaOf(value[0]) } : { type: 'array' }
  }
  if (typeof value === 'object') {
    return {
      type: 'object',
      properties: Object.fromEntries(Object.entries(value).map(([k, v]) => [k, schemaOf(v)])),
    }
  }
  return { type: typeof value }
}

/**
 * The `schema` option for a store seeded with `defaults`. electron-store takes the properties of the root
 * object, so this is that map; the `version` stamp is pinned to the one this build writes, which is what makes a
 * file written under another version unreadable on purpose rather than quietly accepted.
 *
 * @param {{ version: number }} defaults
 * @returns {Record<string, JsonSchema>}
 */
function storeSchema(defaults) {
  return { ...schemaOf(defaults).properties, version: { const: defaults.version } }
}

/** A timestamp safe in a file name on every platform: no colons, no dots. */
const stamp = () => new Date().toISOString().replace(/[:.]/g, '-')

/**
 * Whether electron-store refused a file for its content, as opposed to failing to reach it. Both of those refusals
 * are Errors it throws itself.
 *
 * @param {any} error Whatever opening the store threw.
 * @returns {error is Error}
 */
const isBadFile = (error) =>
  error?.name === 'SyntaxError' || String(error?.message).startsWith('Config schema violation:')

/**
 * The subset of an electron-store instance the app and its tests use.
 *
 * @typedef {{
 *   store: Record<string, unknown>,
 *   get(key: string): unknown,
 *   set(key: string, value: unknown): void,
 *   clear(): void,
 * }} SettingsStore
 */

/**
 * A file `createStores` could not use, and so kept under another name rather than replace.
 *
 * @typedef {object} SetAside
 * @property {'settings' | 'session'} what Which store: the file's name without its extension.
 * @property {string} keptAs Where the original now is — the full path.
 * @property {string} reason The parser's or the schema's own message.
 */

/**
 * @typedef {object} StoreOptions
 * @property {string} cwd
 * @property {'settings' | 'session'} name
 * @property {Record<string, unknown> & { version: number }} defaults
 * @property {Record<string, JsonSchema>} schema
 */

/**
 * Open one store. A file electron-store cannot parse, or that breaks the schema, is **renamed aside rather than
 * replaced**: the defaults a fresh store then seeds are a guess, and the file was the only copy of whatever the
 * user had set. What was kept, and why, is pushed onto `setAside` for the window to say.
 *
 * Any other failure — a folder that cannot be reached, a rename that does not work — is rethrown, so
 * startupFailure.cjs reports it. Overwriting the file because it could not be moved would be the loss this
 * exists to prevent.
 *
 * @param {new (options: StoreOptions) => SettingsStore} Store electron-store's class.
 * @param {StoreOptions} options
 * @param {SetAside[]} setAside
 * @returns {SettingsStore}
 */
function openStore(Store, options, setAside) {
  try {
    return new Store(options)
  } catch (error) {
    if (!isBadFile(error)) throw error
    const file = path.join(options.cwd, `${options.name}.json`)
    const keptAs = `${file}.corrupt-${stamp()}`
    fs.renameSync(file, keptAs)
    setAside.push({ what: options.name, keptAs, reason: error.message })
    return new Store(options)
  }
}

/**
 * Construct the settings + session stores. `cwd` sets the storage directory (main passes its config dir;
 * tests pass a temp dir); `libraryPath` fills the machine-dependent default the renderer can't resolve.
 * electron-store persists atomically and seeds these defaults. A file it cannot use is kept aside (see
 * `openStore`) and listed in the returned `setAside`; the same schema refuses a wrongly shaped write.
 *
 * @param {{ cwd: string, libraryPath?: string }} options
 * @returns {Promise<{ settings: SettingsStore, session: SettingsStore, setAside: SetAside[] }>}
 */
async function createStores({ cwd, libraryPath }) {
  const { default: Store } = await import('electron-store')
  const settingsDefaults = structuredClone(SETTINGS_DEFAULTS)
  if (libraryPath) {
    settingsDefaults.hl7.simulator.libraryPath = libraryPath
  }
  /** @type {SetAside[]} */
  const setAside = []
  const settings = openStore(
    Store,
    { cwd, name: 'settings', defaults: settingsDefaults, schema: storeSchema(settingsDefaults) },
    setAside,
  )
  const session = openStore(
    Store,
    { cwd, name: 'session', defaults: SESSION_DEFAULTS, schema: storeSchema(SESSION_DEFAULTS) },
    setAside,
  )
  return { settings, session, setAside }
}

module.exports = {
  SIMULATOR_CONNECTION,
  RECEIVER_CONNECTION,
  DEFAULT_TARGET_PROFILE,
  SETTINGS_DEFAULTS,
  SESSION_DEFAULTS,
  createStores,
}
