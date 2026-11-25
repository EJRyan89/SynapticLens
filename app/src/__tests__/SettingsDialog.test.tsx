import { render, screen, fireEvent, within, waitFor } from '@testing-library/react'
import { describe, it, expect, beforeEach, vi } from 'vitest'
import { PROFILE_CATALOGUE } from '../test/profileCatalogue.js'

// The HL7 tab's conformance target reads the served profile catalogue — the dialog's only API call, and the
// reason these tests wait for anything at all.
vi.mock('../api/http.js', () => ({
  Api: { profileCatalogue: vi.fn(() => Promise.resolve(PROFILE_CATALOGUE)) },
}))

import { SettingsProvider } from '../settings/SettingsProvider.jsx'
import SettingsDialog from '../settings/SettingsDialog.jsx'
import i18n from '../i18n/index.js'

function renderDialog() {
  return render(
    <SettingsProvider>
      <SettingsDialog open onClose={() => {}} />
    </SettingsProvider>,
  )
}

describe('SettingsDialog theme selection', () => {
  beforeEach(async () => {
    localStorage.clear()
    // Reset the locale before anything mounts (so the re-render can't warn about act) — the pseudo-locale
    // test below flips it, and we must not leak that into the other tests in this file.
    await i18n.changeLanguage('en')
  })

  it('offers Light/Dark/System and applies the choice to <html data-theme>', () => {
    renderDialog()

    expect(screen.getByRole('radio', { name: 'Light' })).toBeInTheDocument()
    expect(screen.getByRole('radio', { name: 'Dark' })).toBeInTheDocument()
    expect(screen.getByRole('radio', { name: 'System' })).toBeInTheDocument()

    fireEvent.click(screen.getByRole('radio', { name: 'Dark' }))
    expect(screen.getByRole('radio', { name: 'Dark' })).toHaveAttribute('aria-checked', 'true')
    expect(document.documentElement.getAttribute('data-theme')).toBe('dark')
    // No Electron bridge in jsdom -> persisted to the localStorage settings object under common.theme.
    expect(JSON.parse(localStorage.getItem('synapticlens.settings')!).common.theme).toBe('dark')

    fireEvent.click(screen.getByRole('radio', { name: 'Light' }))
    expect(document.documentElement.getAttribute('data-theme')).toBe('light')
  })

  it('toggles "Restore tabs on launch" and persists it', () => {
    renderDialog()

    const toggle = screen.getByRole('checkbox', { name: 'Restore tabs on launch' })
    expect(toggle).not.toBeChecked()

    fireEvent.click(toggle)
    expect(toggle).toBeChecked()
    expect(
      JSON.parse(localStorage.getItem('synapticlens.settings')!).common.restoreTabsOnLaunch,
    ).toBe(true)
  })

  it('toggles "Remember feed/detail split position" (off by default) and persists it', () => {
    renderDialog()

    const toggle = screen.getByRole('checkbox', { name: 'Remember feed/detail split position' })
    expect(toggle).not.toBeChecked() // off by default — matches peer tools

    fireEvent.click(toggle)
    expect(toggle).toBeChecked()
    expect(JSON.parse(localStorage.getItem('synapticlens.settings')!).common.persistFeedSplit).toBe(
      true,
    )
  })

  it('defaults to the General node and switches to HL7', () => {
    renderDialog()

    // Scoped to the module rail: the General *node* and its General *tab* share a label, the same way the HL7
    // node has a General tab of its own. The rail is the first tablist.
    const rail = within(screen.getAllByRole('tablist')[0])
    // General is active by default → theme controls visible.
    expect(rail.getByRole('tab', { name: 'General' })).toHaveAttribute('aria-selected', 'true')
    expect(screen.getByRole('radio', { name: 'System' })).toBeInTheDocument()

    fireEvent.click(rail.getByRole('tab', { name: 'HL7' }))
    expect(rail.getByRole('tab', { name: 'HL7' })).toHaveAttribute('aria-selected', 'true')
    expect(screen.queryByRole('radio', { name: 'System' })).not.toBeInTheDocument()
    // HL7 leads with its General tab (module-wide preferences), so the notation control shows.
    expect(screen.getByRole('radio', { name: 'Dot — MSH.7' })).toBeInTheDocument()
  })

  it('renders a section description under its heading, before the controls', () => {
    renderDialog()
    fireEvent.click(screen.getByRole('tab', { name: 'HL7' }))
    fireEvent.click(screen.getByRole('tab', { name: 'Simulator' }))

    const heading = screen.getByRole('heading', { name: 'Message library' })
    const section = heading.closest('section')!
    const description = within(section).getByText(/Where reusable HL7 messages/i)
    const input = within(section).getByLabelText('Message library folder')

    // Explanation precedes the inputs rather than trailing after them.
    expect(
      heading.compareDocumentPosition(description) & Node.DOCUMENT_POSITION_FOLLOWING,
    ).toBeTruthy()
    expect(
      description.compareDocumentPosition(input) & Node.DOCUMENT_POSITION_FOLLOWING,
    ).toBeTruthy()
  })

  it('gives each node its own tab strip, carrying only the tabs of that node', () => {
    // The dialog still hides the strip for a node with a single tab, but **no node has one any more** — General
    // gained Theme — so nothing here can exercise that branch. What is asserted instead is the property that
    // still has a node to prove it: a strip belongs to its node and does not leak another's tabs.
    renderDialog()
    const rail = within(screen.getAllByRole('tablist')[0])

    expect(screen.getAllByRole('tablist')).toHaveLength(2) // modules + General's tabs
    expect(screen.getByRole('tab', { name: 'Theme' })).toBeInTheDocument()
    expect(screen.queryByRole('tab', { name: 'Simulator' })).not.toBeInTheDocument()

    fireEvent.click(rail.getByRole('tab', { name: 'HL7' }))
    expect(screen.getAllByRole('tablist')).toHaveLength(2) // modules + HL7's tabs
    expect(screen.getByRole('tab', { name: 'Receiver' })).toBeInTheDocument()
    expect(screen.queryByRole('tab', { name: 'Theme' })).not.toBeInTheDocument()
  })

  it('switches between HL7 tabs and resets to the first tab when the node changes', () => {
    renderDialog()
    fireEvent.click(screen.getByRole('tab', { name: 'HL7' }))

    fireEvent.click(screen.getByRole('tab', { name: 'Receiver' }))
    expect(screen.getByTestId('recv-connection')).toBeInTheDocument()
    expect(screen.queryByTestId('sim-connection')).not.toBeInTheDocument()

    // Leaving and re-entering HL7 lands back on its first tab (General), not the stale Receiver tab.
    // Scope to the modules tablist: "General" names both a module node and HL7's first tab.
    const modules = within(screen.getByRole('tablist', { name: 'Settings modules' }))
    fireEvent.click(modules.getByRole('tab', { name: 'General' }))
    fireEvent.click(modules.getByRole('tab', { name: 'HL7' }))
    expect(screen.getByRole('radio', { name: 'Dot — MSH.7' })).toBeInTheDocument()
    expect(screen.queryByTestId('recv-connection')).not.toBeInTheDocument()
  })

  it('edits the receiver connection default and persists it', () => {
    renderDialog()
    fireEvent.click(screen.getByRole('tab', { name: 'HL7' }))
    fireEvent.click(screen.getByRole('tab', { name: 'Receiver' }))

    const recvForm = screen.getByTestId('recv-connection')
    fireEvent.change(within(recvForm).getByTestId('port'), { target: { value: '7000' } })

    expect(
      JSON.parse(localStorage.getItem('synapticlens.settings')!).hl7.receiver.connection.port,
    ).toBe(7000)
  })

  it('switches the HL7 field-path notation on the General tab and persists it', () => {
    renderDialog()
    // HL7 opens on its General tab, which carries the field-path notation choice.
    fireEvent.click(screen.getByRole('tab', { name: 'HL7' }))

    // Defaults to dot; switching to dash persists under hl7.fieldPathNotation.
    expect(screen.getByRole('radio', { name: 'Dot — MSH.7' })).toHaveAttribute(
      'aria-checked',
      'true',
    )
    fireEvent.click(screen.getByRole('radio', { name: 'Dash — MSH-7' }))
    expect(screen.getByRole('radio', { name: 'Dash — MSH-7' })).toHaveAttribute(
      'aria-checked',
      'true',
    )
    expect(JSON.parse(localStorage.getItem('synapticlens.settings')!).hl7.fieldPathNotation).toBe(
      'dash',
    )
  })

  it('offers taking the target a message set claims as a setting, off until chosen', async () => {
    renderDialog()
    fireEvent.click(screen.getByRole('tab', { name: 'HL7' }))

    const apply = await screen.findByRole('checkbox', {
      name: 'Check against the target a message set claims',
    })
    expect(apply).not.toBeChecked()

    fireEvent.click(apply)
    expect(
      JSON.parse(localStorage.getItem('synapticlens.settings')!).hl7.validator.applyClaimedTarget,
    ).toBe(true)
  })

  it('shows the conformance target on the General tab and persists a profile toggle', async () => {
    renderDialog()
    fireEvent.click(screen.getByRole('tab', { name: 'HL7' }))

    // HL7 opens on General, which leads with the conformance target. What the control *does* with a profile —
    // implication, version gating, content modules — is StandardPicker's own suite; what this owns is that the
    // dialog wires it through to the settings file.
    await waitFor(() => expect(screen.getByTestId('profile-pcd-acm')).toBeInTheDocument())
    expect(screen.getByTestId('hl7-version-V26')).toHaveAttribute('aria-checked', 'true')

    const dec = screen.getByTestId('profile-pcd-dec')
    expect(dec).toBeChecked() // the default target applies IHE PCD DEC

    fireEvent.click(dec)
    expect(JSON.parse(localStorage.getItem('synapticlens.settings')!).hl7.standard).toEqual({
      version: 'V26',
      profiles: [],
    })

    fireEvent.click(dec)
    expect(JSON.parse(localStorage.getItem('synapticlens.settings')!).hl7.standard).toEqual({
      version: 'V26',
      profiles: [{ profileId: 'pcd-dec' }],
    })
  })

  it('switches the display language to the pseudo-locale and persists it', async () => {
    renderDialog()

    fireEvent.change(screen.getByTestId('language'), { target: { value: 'en-XA' } })

    // i18n.changeLanguage is async and re-renders every translated component; awaiting it flushes
    // those updates inside act() (otherwise React warns about updates not wrapped in act).
    await waitFor(() => expect(i18n.language).toBe('en-XA'))
    expect(JSON.parse(localStorage.getItem('synapticlens.settings')!).common.language).toBe('en-XA')
  })

  it('edits the HL7 message library path and persists it', () => {
    renderDialog()
    fireEvent.click(screen.getByRole('tab', { name: 'HL7' }))
    fireEvent.click(screen.getByRole('tab', { name: 'Simulator' }))

    const input = screen.getByLabelText('Message library folder')
    fireEvent.change(input, { target: { value: 'D:\\hl7\\library' } })

    expect(
      JSON.parse(localStorage.getItem('synapticlens.settings')!).hl7.simulator.libraryPath,
    ).toBe('D:\\hl7\\library')
  })

  it('edits the simulator connection default and persists it', () => {
    renderDialog()
    fireEvent.click(screen.getByRole('tab', { name: 'HL7' }))
    fireEvent.click(screen.getByRole('tab', { name: 'Simulator' }))

    const simForm = screen.getByTestId('sim-connection')
    fireEvent.change(within(simForm).getByTestId('port'), { target: { value: '6000' } })

    expect(
      JSON.parse(localStorage.getItem('synapticlens.settings')!).hl7.simulator.connection.port,
    ).toBe(6000)
  })
})

describe('SettingsDialog feed columns', () => {
  beforeEach(async () => {
    localStorage.clear()
    await i18n.changeLanguage('en')
  })

  const simColumns = () =>
    JSON.parse(localStorage.getItem('synapticlens.settings')!).hl7.simulator.feedColumns

  // Open Settings → HL7 → Simulator. Feed columns + buffer now live on the HL7 per-domain tabs (no separate
  // Feeds node); scope to the modules tablist for the HL7 click since "Simulator" also names an HL7 tab.
  const openHl7Simulator = () => {
    renderDialog()
    const modules = within(screen.getByRole('tablist', { name: 'Settings modules' }))
    fireEvent.click(modules.getByRole('tab', { name: 'HL7' }))
    fireEvent.click(screen.getByRole('tab', { name: 'Simulator' }))
  }

  it('nests the feed controls under HL7 per-domain tabs, with no top-level Feeds node', () => {
    renderDialog()
    const modules = within(screen.getByRole('tablist', { name: 'Settings modules' }))
    // The left rail is General / HL7 only — the old top-level Feeds node is gone.
    expect(modules.queryByRole('tab', { name: 'Feeds' })).not.toBeInTheDocument()

    fireEvent.click(modules.getByRole('tab', { name: 'HL7' }))
    fireEvent.click(screen.getByRole('tab', { name: 'Simulator' }))
    // The Simulator tab is now the one-stop: connection form + column + buffer controls together.
    expect(screen.getByTestId('sim-connection')).toBeInTheDocument()
    expect(screen.getByRole('checkbox', { name: 'Type' })).toBeInTheDocument()
    expect(screen.getByLabelText('Limit by')).toBeInTheDocument()

    // The Receiver tab likewise carries its own column + buffer controls.
    fireEvent.click(screen.getByRole('tab', { name: 'Receiver' }))
    expect(screen.getByTestId('recv-connection')).toBeInTheDocument()
    expect(screen.getByRole('checkbox', { name: 'Sender' })).toBeInTheDocument()
    expect(screen.getByLabelText('Limit by')).toBeInTheDocument()
  })

  it('hides a column by unchecking it, persisting the reduced set', () => {
    openHl7Simulator()
    fireEvent.click(screen.getByRole('checkbox', { name: 'Bytes' }))
    expect(simColumns()).toEqual(['time', 'sender', 'controlId', 'type', 'ack']) // bytes removed, order otherwise intact
  })

  it('reorders a column with the up button and persists the new order', () => {
    openHl7Simulator()
    // Move Type up past Control ID, which sits between it and Sender.
    fireEvent.click(screen.getByRole('button', { name: 'Move Type up' }))
    expect(simColumns()).toEqual(['time', 'sender', 'type', 'controlId', 'bytes', 'ack'])
  })

  it('disables the checkbox of the last remaining visible column', () => {
    // Seed a config down to a single visible column; it must not be uncheckable.
    localStorage.setItem(
      'synapticlens.settings',
      JSON.stringify({ version: 1, hl7: { simulator: { feedColumns: ['type'] } } }),
    )
    openHl7Simulator()
    expect(screen.getByRole('checkbox', { name: 'Type' })).toBeDisabled()
  })

  /**
   * Copying keeps the source's order and drops what the target cannot render.
   *
   * **No column is exclusive to either side**, so a column one side has and the other lacks cannot demonstrate
   * the drop. The real case is a *stale* id — a column removed since the config was saved — which is what this
   * uses.
   */
  it('copies the receiver config into the simulator, dropping ids the registry no longer knows', () => {
    localStorage.setItem(
      'synapticlens.settings',
      JSON.stringify({
        version: 1,
        hl7: { receiver: { feedColumns: ['ack', 'retired-column', 'time'] } },
      }),
    )
    openHl7Simulator()
    fireEvent.click(screen.getByRole('button', { name: 'Copy from Receiver' }))
    expect(simColumns()).toEqual(['ack', 'time']) // unknown id dropped, source order preserved
  })

  const simBuffer = () =>
    JSON.parse(localStorage.getItem('synapticlens.settings')!).hl7.simulator.feedBuffer

  it('shows the buffer control and persists a mode + value change', () => {
    openHl7Simulator()

    // Defaults to the message-count bound; the value field is labelled for that mode.
    const mode = screen.getByLabelText('Limit by')
    expect(mode).toHaveValue('messages')
    fireEvent.change(screen.getByLabelText('Messages to keep'), { target: { value: '250' } })
    expect(simBuffer()).toMatchObject({ mode: 'messages', messages: 250 })

    // Switching to the time window swaps the value field; the other modes' stored values are preserved.
    fireEvent.change(mode, { target: { value: 'time' } })
    expect(simBuffer()).toMatchObject({ mode: 'time', messages: 250 })
    expect(screen.getByLabelText('Minutes to keep')).toBeInTheDocument()
    expect(screen.queryByLabelText('Messages to keep')).not.toBeInTheDocument()
  })

  // One change event per keystroke: a single change to the final value passes whether or not an intermediate
  // prefix — the empty field, `0`, `0.` — was rewritten on the way there. The old handler wrote 1 for each.
  // (jsdom reads the incomplete `0.` back as empty, as a browser may, so the check is that nothing became 1.)
  it('keeps every prefix of a fractional bound as typed, rather than rewriting it', () => {
    openHl7Simulator()
    fireEvent.change(screen.getByLabelText('Limit by'), { target: { value: 'time' } })
    const minutes = screen.getByLabelText('Minutes to keep')

    for (const prefix of ['', '0', '0.', '0.5']) {
      fireEvent.change(minutes, { target: { value: prefix } })
      expect(minutes).not.toHaveValue(1)
    }
    expect(minutes).toHaveValue(0.5)
    expect(simBuffer()).toMatchObject({ mode: 'time', minutes: 0.5 })
  })

  it('leaves the stored bound alone while the field is empty, and shows it again on blur', () => {
    openHl7Simulator()
    const messages = screen.getByLabelText('Messages to keep')
    fireEvent.change(messages, { target: { value: '250' } })

    // The old handler wrote 1 here, on the keystroke that emptied the field.
    fireEvent.change(messages, { target: { value: '' } })
    expect(messages).toHaveDisplayValue('')
    expect(simBuffer()).toMatchObject({ messages: 250 })

    fireEvent.blur(messages)
    expect(messages).toHaveValue(250)
  })

  it('hides the value field entirely for the unlimited mode', () => {
    openHl7Simulator()
    fireEvent.change(screen.getByLabelText('Limit by'), { target: { value: 'unlimited' } })
    expect(simBuffer()).toMatchObject({ mode: 'unlimited' })
    expect(screen.queryByLabelText('Messages to keep')).not.toBeInTheDocument()
    expect(screen.queryByLabelText('Minutes to keep')).not.toBeInTheDocument()
  })
})

// A note beside a check names the target it is checked against and offers to change it; that has to land on the
// tab that changes it, not on whichever page the dialog was last left on.
describe('SettingsDialog opened at a place', () => {
  beforeEach(async () => {
    localStorage.clear()
    await i18n.changeLanguage('en')
  })

  const dialog = (open: boolean, at?: { node: string; tab?: string }) => (
    <SettingsProvider>
      <SettingsDialog open={open} onClose={() => {}} at={at} />
    </SettingsProvider>
  )

  it('opens on the node and tab it is given', () => {
    render(dialog(true, { node: 'hl7', tab: 'hl7General' }))

    expect(screen.getByRole('tab', { name: 'HL7' })).toHaveAttribute('aria-selected', 'true')
    expect(screen.getByRole('tab', { name: 'General', selected: true })).toHaveAttribute(
      'id',
      'settings-tab-hl7General',
    )
  })

  it('goes there again on each opening, wherever it was left', () => {
    const { rerender } = render(dialog(true, { node: 'hl7', tab: 'hl7General' }))
    fireEvent.click(screen.getByRole('tab', { name: 'Receiver' }))
    rerender(dialog(false, { node: 'hl7', tab: 'hl7General' }))

    rerender(dialog(true, { node: 'hl7', tab: 'hl7General' }))

    expect(screen.getByRole('tab', { name: 'General', selected: true })).toHaveAttribute(
      'id',
      'settings-tab-hl7General',
    )
  })

  it('opened with no place, stays where it was — the gear’s behaviour', () => {
    const { rerender } = render(dialog(true))
    fireEvent.click(screen.getByRole('tab', { name: 'HL7' }))
    rerender(dialog(false))

    rerender(dialog(true))

    expect(screen.getByRole('tab', { name: 'HL7' })).toHaveAttribute('aria-selected', 'true')
  })
})

describe('SettingsDialog dismissal and keyboard navigation', () => {
  beforeEach(async () => {
    localStorage.clear()
    await i18n.changeLanguage('en')
  })

  function renderWithClose(onClose: () => void) {
    return render(
      <SettingsProvider>
        <SettingsDialog open onClose={onClose} />
      </SettingsProvider>,
    )
  }

  it('closes on Escape', () => {
    const onClose = vi.fn()
    renderWithClose(onClose)
    // The listener is on document, not the panel, so Escape works wherever focus happens to be — including
    // inside a text field deep in a tab. Before this there was no keyboard way out of the dialog at all.
    fireEvent.keyDown(document, { key: 'Escape' })
    expect(onClose).toHaveBeenCalled()
  })

  it('stops listening for Escape once closed', () => {
    const onClose = vi.fn()
    const { rerender } = renderWithClose(onClose)
    rerender(
      <SettingsProvider>
        <SettingsDialog open={false} onClose={onClose} />
      </SettingsProvider>,
    )
    fireEvent.keyDown(document, { key: 'Escape' })
    expect(onClose).not.toHaveBeenCalled()
  })

  it('closes on a backdrop click but not on a click inside the panel', () => {
    const onClose = vi.fn()
    const { container } = renderWithClose(onClose)

    fireEvent.click(screen.getByRole('dialog'))
    expect(onClose).not.toHaveBeenCalled()

    // The backdrop dismisses by checking the click landed on itself rather than by having the panel swallow
    // the event, which is what let the panel's stopPropagation handler go away entirely.
    fireEvent.click(container.querySelector('[role="presentation"]')!)
    expect(onClose).toHaveBeenCalled()
  })

  it('moves between module nodes with the vertical arrows', () => {
    renderWithClose(() => {})
    const modules = screen.getByRole('tablist', { name: 'Settings modules' })
    const nodes = within(modules).getAllByRole('tab')
    expect(nodes.map((n) => n.getAttribute('tabindex'))).toEqual(['0', '-1'])

    fireEvent.keyDown(nodes[0], { key: 'ArrowDown' })
    expect(within(modules).getAllByRole('tab')[1]).toHaveAttribute('aria-selected', 'true')
  })

  it('moves between section tabs with the horizontal arrows', () => {
    renderWithClose(() => {})
    // HL7 is the node with more than one tab, so its section strip is the one that renders.
    const modules = screen.getByRole('tablist', { name: 'Settings modules' })
    fireEvent.click(within(modules).getAllByRole('tab')[1])

    const sections = screen.getByRole('tablist', { name: 'Settings sections' })
    const sectionTabs = within(sections).getAllByRole('tab')
    fireEvent.keyDown(sectionTabs[0], { key: 'ArrowRight' })
    expect(within(sections).getAllByRole('tab')[1]).toHaveAttribute('aria-selected', 'true')
  })
})
