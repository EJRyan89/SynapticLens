/**
 * How a patient identifier is rendered in a live feed.
 *
 * **This governs the feed only.** The message viewer shows the full raw message, PID-3 included, and
 * `GET /api/streams/{id}/messages/{index}` returns it — inspecting messages faithfully is what this tool is
 * for. So masking here changes what is readable while scrolling a list; it does not protect the identifier and
 * must never be described as though it does.
 */
export type PatientIdDisplay = 'full' | 'masked'

/** Shown as-is unless the operator asks otherwise: the column is opt-in, so nothing appears unrequested. */
export const DEFAULT_PATIENT_ID_DISPLAY: PatientIdDisplay = 'full'

/** How many trailing characters survive a mask — enough to tell rows apart, not enough to read the id. */
const VISIBLE_SUFFIX = 4

const DOT = '•'

/**
 * Apply the display policy to one identifier.
 *
 * Masking keeps a trailing fragment so a scanning operator can still see that two rows differ, which is most of
 * what the column is for. An identifier too short to leave a fragment is masked **entirely** rather than partly:
 * revealing three of four characters would defeat the point while looking like it had not.
 */
export function maskPatientId(patientId: string, display: PatientIdDisplay): string {
  if (display === 'full' || patientId.length === 0) {
    return patientId
  }

  if (patientId.length <= VISIBLE_SUFFIX) {
    return DOT.repeat(patientId.length)
  }

  return DOT.repeat(patientId.length - VISIBLE_SUFFIX) + patientId.slice(-VISIBLE_SUFFIX)
}
