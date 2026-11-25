/**
 * Dotted paths into the settings object, for the `get`/`set` pair from `useSettings()`.
 *
 * These live in their own module rather than beside a panel because several are read by two panels at once —
 * the Simulator tab needs the Receiver's feed-columns path to offer "copy from Receiver", and vice versa. A
 * `.ts` module rather than a `.tsx` one so Fast Refresh stays happy: a `.tsx` file should export only
 * components.
 *
 * They are string literals rather than a typed accessor because `get`/`set` are path-based by design; a typo
 * here reads back the fallback instead of failing, which is the trade the settings context already makes.
 */
/** Which landing layout to render — read by `App`, written by the General settings panel. */
export const LANDING_LAYOUT = 'common.landing.layout'
export const LIBRARY_PATH = 'hl7.simulator.libraryPath'
export const SIM_CONNECTION = 'hl7.simulator.connection'
export const RECV_CONNECTION = 'hl7.receiver.connection'
export const SIM_FEED_COLUMNS = 'hl7.simulator.feedColumns'
export const RECV_FEED_COLUMNS = 'hl7.receiver.feedColumns'
export const SIM_FEED_BUFFER = 'hl7.simulator.feedBuffer'
export const RECV_FEED_BUFFER = 'hl7.receiver.feedBuffer'
export const HL7_STANDARD = 'hl7.standard'
export const APPLY_CLAIMED_TARGET = 'hl7.validator.applyClaimedTarget'
/** How much of a patient identifier the *feeds* show. Deliberately module-wide: it is a display posture,
    not a per-stream knob. */
export const PATIENT_ID_DISPLAY = 'hl7.patientIdDisplay'
