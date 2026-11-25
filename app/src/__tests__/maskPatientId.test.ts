import { describe, it, expect } from 'vitest'
import {
  maskPatientId,
  DEFAULT_PATIENT_ID_DISPLAY,
  type PatientIdDisplay,
} from '../shared/maskPatientId.js'

describe('maskPatientId', () => {
  it('returns the identifier untouched when the policy is full', () => {
    expect(maskPatientId('PAT1234567', 'full')).toBe('PAT1234567')
  })

  it('keeps a trailing fragment so rows stay tellable apart', () => {
    // Ten characters, four visible: six dots then the tail. Written out rather than computed, so a change to
    // how much survives is a failing test rather than a silently-agreeing one.
    expect(maskPatientId('PAT1234567', 'masked')).toBe('••••••4567')
  })

  /**
   * An identifier too short to leave a fragment is masked entirely.
   *
   * Revealing three of four characters would defeat the point while looking like it had not — the failure mode
   * worth pinning, because it only shows up on short identifiers that a longer fixture never exercises.
   */
  it('masks a short identifier completely rather than mostly', () => {
    expect(maskPatientId('1234', 'masked')).toBe('••••')
    expect(maskPatientId('12', 'masked')).toBe('••')
  })

  it('leaves an absent identifier as the empty string under either policy', () => {
    for (const display of ['full', 'masked'] as PatientIdDisplay[]) {
      expect(maskPatientId('', display)).toBe('')
    }
  })

  // The column is opt-in, so nothing appears unrequested; once requested, the honest default is the value the
  // tool actually holds. An independent literal, not a read of the constant under test.
  it('defaults to showing the identifier in full', () => {
    expect(DEFAULT_PATIENT_ID_DISPLAY).toBe('full')
  })
})
