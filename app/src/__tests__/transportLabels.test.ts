import { describe, it, expect } from 'vitest'
import { transportLabel } from '../shared/transportLabels.js'

describe('transportLabel', () => {
  it('maps protocol/framing acronyms to proper casing', () => {
    expect(transportLabel('Tcp')).toBe('TCP')
    expect(transportLabel('Udp')).toBe('UDP')
    expect(transportLabel('Http')).toBe('HTTP')
    expect(transportLabel('Mllp')).toBe('MLLP')
  })

  it('passes non-acronym and unknown values through unchanged', () => {
    expect(transportLabel('Raw')).toBe('Raw')
    expect(transportLabel('Client')).toBe('Client')
    expect(transportLabel('Server')).toBe('Server')
    expect(transportLabel('Whatever')).toBe('Whatever')
  })
})
