import { describe, it, expect } from 'vitest'
import { findRuleDrift, readDocumentedRules } from '../../scripts/lib/rule-inventory.mjs'

// The drift this guards against is a rule whose severity changes in .editorconfig while the guidelines still
// describe the old regime — which happened when IDE0055 began failing the build while layout was still
// documented as a convention.

const inventoryDoc = (text: string) => ({ name: 'guidelines.md', text })

describe('findRuleDrift', () => {
  it('fails when a rule that breaks the build is not in the inventory', () => {
    const failures = findRuleDrift({
      editorconfig: 'dotnet_diagnostic.IDE0055.severity = warning',
      inventoryDoc: inventoryDoc('We enforce nothing worth naming.'),
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('IDE0055')
  })

  it('passes once that rule is documented', () => {
    const failures = findRuleDrift({
      editorconfig: 'dotnet_diagnostic.IDE0055.severity = warning',
      inventoryDoc: inventoryDoc('Layout is gated by `IDE0055`.'),
    })

    expect(failures).toEqual([])
  })

  it('does not require a rule that is switched off to be documented', () => {
    // A rule set to `none` cannot fail anyone's build, so the inventory need not carry it.
    const failures = findRuleDrift({
      editorconfig: 'dotnet_diagnostic.IDE0058.severity = none',
      inventoryDoc: inventoryDoc('Nothing here.'),
    })

    expect(failures).toEqual([])
  })

  it('fails when a document names a rule nothing configures', () => {
    const failures = findRuleDrift({
      editorconfig: '',
      inventoryDoc: inventoryDoc('We gate `IDE9999`.'),
    })

    expect(failures).toHaveLength(1)
    expect(failures[0]).toContain('IDE9999')
  })

  it('allows rules that are enforced outside .editorconfig', () => {
    // CS1591 is a compiler warning governed by NoWarn, not a dotnet_diagnostic entry.
    const failures = findRuleDrift({
      editorconfig: '',
      inventoryDoc: inventoryDoc('`CS1591` is re-enabled for the Api project.'),
    })

    expect(failures).toEqual([])
  })

  it('checks narrative docs for existence but does not demand they be complete', () => {
    const failures = findRuleDrift({
      editorconfig: 'dotnet_diagnostic.IDE0011.severity = warning',
      inventoryDoc: inventoryDoc('Braces are gated by `IDE0011`.'),
      narrativeDocs: [{ name: 'CLAUDE.md', text: 'Summary that names no rule at all.' }],
    })

    expect(failures).toEqual([]) // silence in a narrative doc is fine...

    const withGhost = findRuleDrift({
      editorconfig: 'dotnet_diagnostic.IDE0011.severity = warning',
      inventoryDoc: inventoryDoc('Braces are gated by `IDE0011`.'),
      narrativeDocs: [{ name: 'CLAUDE.md', text: 'We also gate `IDE4242`.' }],
    })

    expect(withGhost).toHaveLength(1) // ...naming something unreal is not
    expect(withGhost[0]).toContain('CLAUDE.md')
  })
})

describe('readDocumentedRules', () => {
  it('expands a written range so a shorthand still counts as documented', () => {
    const { all, explicit } = readDocumentedRules('Expression bodies (`IDE0021`–`IDE0027`).')

    expect(all.has('IDE0024')).toBe(true) // covered by the range
    expect(explicit.has('IDE0024')).toBe(false) // but never asked to exist on its own
    expect(explicit.has('IDE0021')).toBe(true) // the endpoints are written out
  })

  it('ignores a range whose endpoints are different rule families', () => {
    const { all } = readDocumentedRules('see `IDE0021`–`CA0027`')

    expect(all.has('IDE0024')).toBe(false)
  })
})
