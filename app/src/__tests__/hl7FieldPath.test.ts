import { describe, it, expect } from 'vitest'
import { detectDelimiters } from '../shared/hl7Delimiters.js'
import {
  formatFieldPath,
  segmentOccurrenceIndex,
  splitSegmentFields,
} from '../shared/hl7FieldPath.js'

describe('formatFieldPath', () => {
  it('joins segment and field with the chosen separator', () => {
    expect(formatFieldPath('MSH', 7, 'dot')).toBe('MSH.7')
    expect(formatFieldPath('MSH', 7, 'dash')).toBe('MSH-7')
    expect(formatFieldPath('PV1', 3, 'dash')).toBe('PV1-3')
  })

  it('defaults to dot notation', () => {
    expect(formatFieldPath('MSH', 10)).toBe('MSH.10')
  })

  it('returns the bare segment when there is no field number', () => {
    expect(formatFieldPath('PID', null, 'dash')).toBe('PID')
    expect(formatFieldPath('PID', undefined, 'dot')).toBe('PID')
  })

  it('brackets a later occurrence, in either notation', () => {
    expect(formatFieldPath('OBX', 3, 'dot', 3)).toBe('OBX[3].3')
    expect(formatFieldPath('OBX', 3, 'dash', 3)).toBe('OBX[3]-3')
    expect(formatFieldPath('OBX', null, 'dot', 12)).toBe('OBX[12]')
  })

  it('omits the bracket for the first occurrence, so ordinary paths are unchanged', () => {
    // The first OBX reads exactly as it did before this existed — the marker is only worth its noise where it
    // distinguishes something.
    expect(formatFieldPath('OBX', 3, 'dot', 1)).toBe('OBX.3')
    expect(formatFieldPath('OBX', 3, 'dot', null)).toBe('OBX.3')
    expect(formatFieldPath('OBX', 3, 'dot', undefined)).toBe('OBX.3')
  })
})

describe('splitSegmentFields', () => {
  it('indexes an ordinary segment by field number', () => {
    // PID-1 = '1', PID-2 = '' (empty), PID-3 = '12345' — a plain split already lines up here.
    expect(splitSegmentFields('PID|1||12345')).toEqual(['PID', '1', '', '12345'])
  })

  it('normalizes MSH so the index is the HL7 field number', () => {
    // MSH-1 *is* the field separator: it is consumed as a delimiter, so a plain split runs one low from
    // MSH-2 onward. Normalized, MSH-3/MSH-4 are the sending application/facility, matching the backend
    // parser (tests/SynapticLens.Hl7.Core.Tests/ParserEncoderPathTests.cs asserts msh[3] == 'SendApp').
    const fields = splitSegmentFields('MSH|^~\\&|SendApp|SendFac')

    expect(fields[1]).toBe('|') // MSH-1, the separator itself
    expect(fields[2]).toBe('^~\\&') // MSH-2, encoding characters
    expect(fields[3]).toBe('SendApp') // MSH-3
    expect(fields[4]).toBe('SendFac') // MSH-4
  })

  it('leaves a segment with no fields alone', () => {
    expect(splitSegmentFields('MSH')).toEqual(['MSH'])
    expect(splitSegmentFields('PID')).toEqual(['PID'])
  })

  it("splits on the message's own separator, and splices that one into MSH-1", () => {
    // MSH-1 is whatever the message declared, so the spliced value has to be that character rather than a
    // literal '|' — and a real pipe sitting in the data must stay data. Both halves are asserted here because
    // either alone passes with the separator hardcoded one way or the other.
    const fields = splitSegmentFields('MSH!@#$%!Send|App!SendFac', detectDelimiters('MSH!@#$%!A!B'))

    expect(fields[1]).toBe('!')
    expect(fields[2]).toBe('@#$%')
    expect(fields[3]).toBe('Send|App')
    expect(fields[4]).toBe('SendFac')
  })
})

describe('segmentOccurrenceIndex', () => {
  // A device-shaped message: several OBX between other segments, which is what makes an occurrence number
  // necessary in the first place.
  const segments = [
    'MSH|^~\\&|App|Fac',
    'PID|1||X',
    'OBR|1',
    'OBX|1|NM|A',
    'NTE|1|P|note',
    'OBX|2|NM|B',
    'OBX|3|NM|C',
  ]

  it('counts only the segments sharing the id, in document order', () => {
    // The occurrence is over OBX alone — the NTE between the first and second must not be counted.
    expect(segmentOccurrenceIndex(segments, 'OBX', 1)).toBe(3)
    expect(segmentOccurrenceIndex(segments, 'OBX', 2)).toBe(5)
    expect(segmentOccurrenceIndex(segments, 'OBX', 3)).toBe(6)
  })

  it('finds a segment that appears once', () => {
    expect(segmentOccurrenceIndex(segments, 'MSH', 1)).toBe(0)
    expect(segmentOccurrenceIndex(segments, 'PID', 1)).toBe(1)
  })

  it('returns -1 when the message has no such occurrence', () => {
    expect(segmentOccurrenceIndex(segments, 'OBX', 4)).toBe(-1)
    expect(segmentOccurrenceIndex(segments, 'PV1', 1)).toBe(-1)
    expect(segmentOccurrenceIndex(segments, 'OBX', 0)).toBe(-1)
  })

  it('matches on the whole segment id, never a prefix', () => {
    // OBR and OBX share two characters; a prefix match would find the wrong row.
    expect(segmentOccurrenceIndex(['OBR|1', 'OBX|1'], 'OBX', 1)).toBe(1)
    expect(segmentOccurrenceIndex(['ZOB|1', 'OB|1'], 'OB', 1)).toBe(1)
  })

  it('finds a segment carrying no fields at all', () => {
    expect(segmentOccurrenceIndex(['MSH|^~\\&|App', 'NTE'], 'NTE', 1)).toBe(1)
  })

  it("reads the segment id up to the message's own separator", () => {
    // With '|' assumed, 'OBX!1' has no separator and the whole line reads as the id — so the OBX is never
    // found and a finding pointing at it silently opens nothing.
    const declared = ['MSH!@#$%!App!Fac', 'PID!1!!X', 'OBX!1!NM!A']

    expect(segmentOccurrenceIndex(declared, 'OBX', 1, detectDelimiters(declared[0]))).toBe(2)
    expect(segmentOccurrenceIndex(declared, 'PID', 1, detectDelimiters(declared[0]))).toBe(1)
  })
})
