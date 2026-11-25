import { render, screen, fireEvent } from '@testing-library/react'
import { describe, it, expect, vi, beforeEach } from 'vitest'
import '../i18n/index.js'
import { SettingsProvider } from '../settings/SettingsProvider.jsx'
import AppTargetNote from '../shared/AppTargetNote.jsx'
import { ShellActionsContext, type ShellActions } from '../workspace/shellActions.js'

// Three checks run against the app-wide conformance target without a picker of their own — importing a source,
// a receiver validating what arrives, a stream checking the acknowledgements it reads back. A newcomer seeing
// DEC-specific findings there had nothing on screen saying DEC was what they were checked against. This is that.

beforeEach(() => {
  localStorage.clear()
})

const renderNote = (what: 'imports' | 'received' | 'acks', shell?: ShellActions) =>
  render(
    <SettingsProvider>
      {shell ? (
        <ShellActionsContext.Provider value={shell}>
          <AppTargetNote what={what} />
        </ShellActionsContext.Provider>
      ) : (
        <AppTargetNote what={what} />
      )}
    </SettingsProvider>,
  )

describe('AppTargetNote', () => {
  it.each([
    ['imports', 'Imports are checked against'],
    ['received', 'Each message is checked against'],
    ['acks', 'Acknowledgements are checked against'],
  ] as const)('names the default target for %s', (what, opening) => {
    renderNote(what)

    // The default target, written out: HL7 v2.6 with IHE PCD DEC.
    expect(screen.getByText(new RegExp(`${opening} HL7 v2\\.6 · DEC`))).toBeInTheDocument()
  })

  it('follows the target the user chose in Settings', () => {
    localStorage.setItem(
      'synapticlens.settings',
      JSON.stringify({
        version: 1,
        hl7: { standard: { version: 'V251', profiles: [{ profileId: 'iti-common' }] } },
      }),
    )
    renderNote('imports')

    expect(screen.getByText(/checked against HL7 v2\.5\.1 · ITI\./)).toBeInTheDocument()
  })

  it('offers to change it, opening Settings at the page that does', () => {
    const shell = { openWorkspace: vi.fn(), openSettings: vi.fn() }
    renderNote('received', shell)

    fireEvent.click(screen.getByRole('button', { name: 'Change' }))

    expect(shell.openSettings).toHaveBeenCalledWith({ node: 'hl7', tab: 'hl7General' })
  })

  it('offers nothing to press outside a shell', () => {
    renderNote('acks')

    expect(screen.queryByRole('button')).not.toBeInTheDocument()
  })
})
