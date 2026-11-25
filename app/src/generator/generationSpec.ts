import type { Hl7StandardSetting } from '../settings/settingsContext.js'
import type { components } from '../api/schema'

type GenerationSpec = components['schemas']['GenerationSpec']

/** The MSH and PID values the spec fills in. Grouped because they share a default and a form section. */
export const CONTENT_FIELDS = [
  'sendingApplication',
  'sendingFacility',
  'receivingApplication',
  'receivingFacility',
  'patientId',
  'patientFamilyName',
  'patientGivenName',
] as const

/**
 * The demographics, which differ from the fields above in one way that matters: their default is *unvalued*.
 *
 * MSH-3..6 and PID-3/5 have working defaults because IHE requires them, so a blank there means "keep the
 * default". PID-11 and PID-13 are required-but-may-be-empty, so a blank there means the field is genuinely
 * absent — which is why they are a separate list with their own heading rather than seven more boxes above.
 *
 * Each is one *component* of its composite; the backend assembles the XAD and the XTN, so nothing here asks
 * the user to type a `^`. The phone is the number alone for the same reason — see `BuildHomePhone`, where the
 * component the number belongs in is not the one it looks like it belongs in.
 */
export const DEMOGRAPHIC_FIELDS = [
  'patientStreet',
  'patientCity',
  'patientState',
  'patientPostalCode',
  'patientPhone',
] as const

export type ContentField = (typeof CONTENT_FIELDS)[number] | (typeof DEMOGRAPHIC_FIELDS)[number]

/**
 * Typed from the generated contract, so a member the backend drops fails `npm run typecheck` rather than
 * silently offering a code PID-8 no longer admits. The wire codes (`F`, `M`, …) never appear here — the
 * backend owns HL7 Table 0001 and these names are what it serializes.
 */
export type AdministrativeSex = NonNullable<components['schemas']['AdministrativeSex']>

/** Typed from the generated contract, so a mode the backend does not know fails `npm run typecheck`. */
export type FieldValueMode = components['schemas']['FieldValueMode']

/** A segment the served offer says can repeat, and the most its position admits — `null` is no bound. */
export type RepeatableSegment = components['schemas']['RepeatableSegment']

/**
 * One row of the field editor.
 *
 * `id` rather than an array index as the React key: rows are removable, and an index key makes React reuse the
 * DOM node of the row that took the removed one's place — so deleting a row visibly moves the text of the row
 * below it into the row above.
 *
 * `text` holds the values as typed, one per line, in *both* modes. A `Textarea` in both is a deliberate
 * departure from an adaptive `Input`/`Textarea` pair: an `Input` cannot show or preserve lines 2+, so switching
 * a row to Uniform would silently discard what was typed. Keeping every value visible means the backend's
 * "applies uniformly but lists N values" warning is about something the user can actually see.
 */
export interface SubstitutionRow {
  readonly id: string
  readonly path: string
  readonly mode: FieldValueMode
  readonly text: string
}

export const emptyRow = (): SubstitutionRow => ({
  id: crypto.randomUUID(),
  path: '',
  mode: 'Uniform',
  text: '',
})

/**
 * One locally defined segment the generated messages carry, after the ones their structure requires.
 *
 * Carries an `id` distinct from the segment id for the same reason `SubstitutionRow` does: the rows are
 * removable, and an array index as the React key makes the removed row's DOM node be reused by its successor.
 *
 * `count` is how many instances each message carries. A local segment is the one kind with no served
 * bound — it is the site's own id, and HL7 limits its repetition no more than it places it — so it is a box on
 * the row rather than an entry in the served list.
 */
export interface LocalSegmentRow {
  readonly id: string
  readonly segmentId: string
  readonly count: number
}

export const emptySegment = (): LocalSegmentRow => ({
  id: crypto.randomUUID(),
  segmentId: '',
  count: 1,
})

/**
 * The values a row carries: its non-blank lines.
 *
 * A newline is the separator because it is the one character an HL7 field value provably cannot contain —
 * segments are newline-delimited — unlike a comma, which appears in real values.
 */
export const valuesOf = (row: SubstitutionRow): string[] =>
  row.text
    .split('\n')
    .map((line) => line.trim())
    .filter((line) => line !== '')

/**
 * Collapse per-message substitution warnings into one row per path.
 *
 * The backend reports a skipped substitution once per message, which is right for the Simulator, where the
 * messages come from a file and genuinely differ. Every message in a *generated* set has the same structure, so
 * a path that missed one missed all of them — reporting it a thousand times would bury one mistake in its own
 * repetitions. The count is kept so nothing is silently thrown away.
 */
export function groupWarningsByPath(
  warnings: readonly { path: string; detail: string }[],
): { path: string; detail: string; count: number }[] {
  const byPath = new Map<string, { path: string; detail: string; count: number }>()
  for (const warning of warnings) {
    const seen = byPath.get(warning.path)
    if (seen) {
      seen.count += 1
    } else {
      byPath.set(warning.path, { path: warning.path, detail: warning.detail, count: 1 })
    }
  }

  return [...byPath.values()]
}

/** Everything the Generator form holds that reaches the spec. */
export interface GenerationForm {
  readonly msgType: string
  readonly standard: Hl7StandardSetting
  readonly count: number
  readonly intervalMs: number
  readonly content: Partial<Record<ContentField, string>>
  readonly birthDate: string
  readonly sex: AdministrativeSex | ''
  readonly subs: readonly SubstitutionRow[]
  readonly segments: readonly LocalSegmentRow[]
  /** The optional segments ticked. */
  readonly optionalSegs: readonly string[]
  /** The optional segments the current target and type offer. */
  readonly offered: readonly string[]
  /** The segments the current target and type can carry more than one of, with each one's bound. */
  readonly repeatable: readonly RepeatableSegment[]
  /** How many instances of each repeatable segment were asked for, keyed by segment id; absent is one. */
  readonly instanceCounts: Readonly<Record<string, number>>
}

/**
 * The repeatable segments the message will actually carry: every required one, and an optional one only while
 * it is ticked. A count for an unticked optional segment has nothing to multiply, and a box for it would invite
 * the backend's refusal.
 */
export function carriedRepeats(
  form: Pick<GenerationForm, 'repeatable' | 'offered' | 'optionalSegs'>,
): RepeatableSegment[] {
  return form.repeatable.filter(
    (r) => !form.offered.includes(r.segment) || form.optionalSegs.includes(r.segment),
  )
}

/** A count as the number it asks for — anything not a whole number above one asks for nothing extra. */
const extraInstances = (n: number | undefined): number | null =>
  n !== undefined && Number.isInteger(n) && n > 1 ? n : null

/** The spec `POST /api/generate` receives for what the form holds. */
export function buildGenerationSpec(form: GenerationForm): GenerationSpec {
  // Only the fields the user actually filled in are sent, so every blank keeps the backend's default rather
  // than overwriting it with an empty string — which under IHE would fail the very rules the defaults satisfy.
  const filled = Object.fromEntries(
    [...CONTENT_FIELDS, ...DEMOGRAPHIC_FIELDS]
      .filter((f) => form.content[f]?.trim())
      .map((f) => [f, form.content[f]?.trim()]),
  )
  // Same rule for the two typed controls: unset is omitted rather than sent as null, so the spec's own
  // default — an unvalued PID-7/PID-8 — is what applies.
  const demographics = {
    ...(form.birthDate ? { patientBirthDate: form.birthDate } : {}),
    ...(form.sex ? { patientSex: form.sex } : {}),
  }
  // Rows are dropped on a blank *path*, never a blank value: setting a field to nothing is a legitimate edit
  // — it is how you generate a message that violates a required field on purpose. A row with a path and no
  // values at all is still sent, so the backend reports it rather than the form deciding silently.
  const fields = form.subs
    .filter((row) => row.path.trim())
    .map((row) => ({ path: row.path.trim(), mode: row.mode, values: valuesOf(row) }))
  // Trimmed and otherwise untouched. A row with no id at all is dropped — the blank-path rule above, since a row
  // with no identity is not a row — but anything actually typed travels exactly as typed, `zxt` included.
  // Which ids are local is the backend's rule, stated once in `RefuseUnusableLocalSegments`, and a form that
  // silently corrected the case would be a second copy of it that could disagree.
  const localSegments = form.segments.map((row) => row.segmentId.trim()).filter((id) => id !== '')
  // Filtered *through* the offer rather than sent as ticked, so a request can never name an id the current
  // offer does not contain even if an in-flight answer raced the click. It also makes the posted order the
  // offer's own, which is deterministic — and meaningless either way, since the published structure decides
  // where each one lands.
  const optionalSegments = form.offered.filter((id) => form.optionalSegs.includes(id))
  // Filtered through the served offer for the reason the ticks are, and sent as typed past that: a count above
  // the bound is the backend's to refuse, with the bound in its sentence, rather than this form's to clamp in
  // silence. A local row's count rides along with its id; a blank id has no count to send.
  const instances = [
    ...carriedRepeats(form).flatMap(({ segment }) => {
      const count = extraInstances(form.instanceCounts[segment])
      return count === null ? [] : [{ segment, count }]
    }),
    ...form.segments.flatMap((row) => {
      const count = extraInstances(row.count)
      const segment = row.segmentId.trim()
      return count === null || segment === '' ? [] : [{ segment, count }]
    }),
  ]

  return {
    msgType: form.msgType,
    standard: form.standard,
    // A count below one would synthesize an empty set, which nothing downstream refuses, so it asks for one.
    count: form.count >= 1 ? form.count : 1,
    intervalMs: form.intervalMs,
    fields,
    optionalSegments,
    localSegments,
    instances,
    ...filled,
    ...demographics,
  }
}
