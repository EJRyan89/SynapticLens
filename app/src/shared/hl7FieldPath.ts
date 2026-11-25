import { DEFAULT_DELIMITERS, type Hl7Delimiters } from './hl7Delimiters.js'
import type { FieldPathNotation } from '../settings/settingsContext.js'

/**
 * Render an HL7 field position for display, e.g. `MSH.7` (dot) or `MSH-7` (dash). The two notations are
 * understood as equivalent; which one the app shows is a user preference (`hl7.fieldPathNotation`). This is the
 * single place field paths are formatted for the UI, so a future notation is one change here.
 *
 * `field` is the 1-based field number; when it is null/undefined the bare segment id is returned. Standards
 * references (docs, conformance citations) deliberately do NOT use this — they follow the standard's own dash
 * notation regardless of the user's display choice.
 *
 * `occurrence` is which segment of that name the path is about, 1-based, and renders as HL7's own `OBX[3]`. It
 * is **omitted at 1 or null**, so the ordinary single-segment path is unchanged and only a genuinely later
 * occurrence carries the marker — a bare `OBX.3` still means the first OBX, which is what it meant before.
 */
export function formatFieldPath(
  segment: string,
  field?: number | null,
  notation: FieldPathNotation = 'dot',
  occurrence?: number | null,
): string {
  const located = occurrence != null && occurrence > 1 ? `${segment}[${occurrence}]` : segment
  if (field == null) {
    return located
  }
  return `${located}${notation === 'dash' ? '-' : '.'}${field}`
}

/**
 * Split a raw segment into its field values **indexed by HL7 field number** — index 1 is field 1, and index 0
 * holds the segment id. This mirrors the MSH normalization the backend parser does, so the two agree on what
 * `MSH-4` means.
 *
 * The subtlety is MSH: **MSH-1 *is* the field separator character**, which a split consumes as a delimiter, so it
 * never appears as an element. A plain split therefore runs one position low from MSH-2 onward — reading MSH-4
 * (sending facility) as MSH-3. Splicing the separator back in at index 1 restores the standard's numbering, and
 * every other segment needs no adjustment because its field 1 is an ordinary value.
 *
 * `delimiters` are the message's own, from `detectDelimiters`. They default to the standard set so a caller
 * holding a single segment and no header still gets the common case right.
 */
export function splitSegmentFields(
  segment: string,
  delimiters: Hl7Delimiters = DEFAULT_DELIMITERS,
): string[] {
  const parts = segment.split(delimiters.field)
  if (parts[0] !== 'MSH' || parts.length === 1) {
    return parts
  }
  return [parts[0], delimiters.field, ...parts.slice(1)]
}

/**
 * Where the given occurrence of a segment sits in a message's segments, or `-1` when the message has no such
 * occurrence. `segments` is the raw message split into lines, in document order.
 *
 * `occurrence` is 1-based over the segments sharing that id — the third OBX is `3` — which is exactly what
 * `ValidationResult.segmentOccurrence` means. **The backend derives that number independently**
 * (`Hl7Validator.SegmentOccurrences`), so the two definitions have to stay the same sentence; nothing but a test
 * couples them.
 */
export function segmentOccurrenceIndex(
  segments: string[],
  id: string,
  occurrence: number,
  delimiters: Hl7Delimiters = DEFAULT_DELIMITERS,
): number {
  if (occurrence < 1) {
    return -1
  }

  let seen = 0
  for (let i = 0; i < segments.length; i++) {
    // The id is everything before the first separator; a segment with no fields at all is just its id.
    const sep = segments[i].indexOf(delimiters.field)
    if ((sep === -1 ? segments[i] : segments[i].slice(0, sep)) !== id) {
      continue
    }
    if (++seen === occurrence) {
      return i
    }
  }

  return -1
}
