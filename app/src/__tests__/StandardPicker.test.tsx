import { render, screen, fireEvent, waitFor } from '@testing-library/react'
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'
import { PROFILE_CATALOGUE } from '../test/profileCatalogue.js'
import { REJECTED_LOADS } from '../test/rejectedLoads.js'

vi.mock('../api/http.js', () => ({
  Api: { profileCatalogue: vi.fn(() => Promise.resolve(PROFILE_CATALOGUE)) },
}))

import { Api } from '../api/http.js'
import StandardPicker from '../shared/StandardPicker.jsx'
import type { Hl7StandardSetting } from '../settings/settingsContext.js'

const V26_ITI: Hl7StandardSetting = { version: 'V26', profiles: [{ profileId: 'iti-common' }] }

/**
 * Render the picker, keeping the ability to feed a new value back.
 *
 * The control is controlled, so a test about what happens *after* a change has to play the parent and hand the
 * next value in — `onChange` alone only shows what was asked for, not what the control then renders.
 */
function renderPicker(value: Hl7StandardSetting) {
  const onChange = vi.fn()
  const view = render(<StandardPicker value={value} onChange={onChange} />)
  return {
    onChange,
    rerender: (next: Hl7StandardSetting) =>
      view.rerender(<StandardPicker value={next} onChange={onChange} />),
  }
}

/**
 * Render the picker and wait for the served catalogue to arrive.
 *
 * Every assertion here is about profiles, and there are none until the fetch resolves — so waiting is part of
 * mounting rather than something each test remembers.
 */
async function mountPicker(value: Hl7StandardSetting = V26_ITI) {
  const { onChange } = renderPicker(value)
  await waitFor(() => expect(screen.getByTestId('profile-pcd-dec')).toBeInTheDocument())
  return onChange
}

const chip = (id: string) => screen.getByTestId(`profile-${id}`)

/** The chip's tooltip lives on the `<label>`, which is the element the user actually points at. */
const tooltipOf = (id: string) => chip(id).closest('label')!.getAttribute('title')

describe('StandardPicker', () => {
  beforeEach(() => {
    vi.mocked(Api.profileCatalogue).mockResolvedValue(PROFILE_CATALOGUE)
  })

  afterEach(() => {
    vi.restoreAllMocks() // the `console.error` spies; the `Api` mocks are `vi.fn`s, which this leaves alone
  })

  it('offers every served profile, and names it by acronym rather than by a sentence', async () => {
    await mountPicker()

    // The list is the served catalogue's, not a copy kept here — a profile the build implements cannot go
    // missing from the picker without the endpoint dropping it too.
    for (const profile of PROFILE_CATALOGUE.profiles) {
      expect(chip(profile.id)).toBeInTheDocument()
    }
    expect(screen.getByRole('checkbox', { name: 'DEC' })).toBe(chip('pcd-dec'))
  })

  it('applies a profile the user ticks, leaving the ones already applied alone', async () => {
    const onChange = await mountPicker()

    fireEvent.click(chip('pcd-acm'))

    expect(onChange).toHaveBeenCalledWith({
      version: 'V26',
      profiles: [{ profileId: 'iti-common' }, { profileId: 'pcd-acm' }],
    })
  })

  /**
   * The defect the served `requires` closes: DEC brings the PCD common layer with it server-side, and the old
   * flat list showed that box clear — so the panel reported a weaker target than the one it sent.
   */
  it('shows a layer pulled in by an applied profile as applied, and says what pulled it', async () => {
    await mountPicker({ version: 'V26', profiles: [{ profileId: 'pcd-dec' }] })

    expect(chip('pcd-common')).toBeChecked()
    expect(chip('pcd-common')).toBeDisabled()
    expect(tooltipOf('pcd-common')).toBe('Applied by DEC')

    // And it is the implication doing it, not the chip being permanently on.
    expect(chip('pcd-common')).toBeInTheDocument()
  })

  it('leaves a common layer removable when nothing requires it', async () => {
    const onChange = await mountPicker({ version: 'V26', profiles: [{ profileId: 'pcd-common' }] })

    expect(chip('pcd-common')).toBeChecked()
    expect(chip('pcd-common')).toBeEnabled()

    fireEvent.click(chip('pcd-common'))
    expect(onChange).toHaveBeenCalledWith({ version: 'V26', profiles: [] })
  })

  /**
   * Every PCD profile is a v2.6 transaction. Before this the whole set ticked happily over v2.5.1 and came back
   * afterwards as eight `ProfileNotDefinedOverVersion` warnings — a target the control could have refused.
   */
  it('refuses a profile the selected version cannot host, and says why', async () => {
    await mountPicker({ version: 'V251', profiles: [] })

    expect(chip('pcd-dec')).toBeDisabled()
    expect(tooltipOf('pcd-dec')).toBe(
      'Defined over HL7 v2.6, so it cannot be applied over the selected version.',
    )

    // A layer claiming no version is applicable over any of them, so it stays offered.
    expect(chip('iti-common')).toBeEnabled()
  })

  it('drops the profiles a newly chosen version cannot host', async () => {
    const onChange = await mountPicker({
      version: 'V26',
      profiles: [{ profileId: 'iti-common' }, { profileId: 'pcd-dec' }],
    })

    fireEvent.click(screen.getByTestId('hl7-version-V251'))

    // Rather than leaving them applied to be reported as unhonourable after the run.
    expect(onChange).toHaveBeenCalledWith({
      version: 'V251',
      profiles: [{ profileId: 'iti-common' }],
    })
  })

  it('offers a content module only once one of its host profiles is applied', async () => {
    await mountPicker()

    // WCM applies within DEC and ACM; with neither applied it constrains nothing, so it is not offered at all
    // rather than sitting disabled behind a tooltip nobody hovers.
    expect(screen.queryByTestId('module-wcm')).not.toBeInTheDocument()
  })

  it('records an enabled content module against its host profile', async () => {
    const onChange = await mountPicker({ version: 'V26', profiles: [{ profileId: 'pcd-acm' }] })

    fireEvent.click(screen.getByTestId('module-wcm'))

    // Against the profile, not beside it — the shape that lets one module be reused across profiles.
    expect(onChange).toHaveBeenCalledWith({
      version: 'V26',
      profiles: [{ profileId: 'pcd-acm', contentModules: ['wcm'] }],
    })
  })

  it('summarises the target that is actually applied, implied layers included', async () => {
    await mountPicker({
      version: 'V26',
      profiles: [{ profileId: 'iti-common' }, { profileId: 'pcd-dec' }],
    })

    // PCD is in the summary without having been ticked, which is the whole point: this is the target sent.
    expect(screen.getByTestId('target-summary')).toHaveTextContent('HL7 v2.6 · ITI · PCD · DEC')
  })

  it('explains a chip while it has focus, so an acronym is not the only thing on offer', async () => {
    await mountPicker()

    fireEvent.focus(chip('pcd-memls'))
    expect(screen.getByTestId('target-summary')).toHaveTextContent(
      'Location Services · PCD-16 · PCD Revision 10.0 2025',
    )

    fireEvent.blur(chip('pcd-memls'))
    expect(screen.getByTestId('target-summary')).toHaveTextContent('HL7 v2.6 · ITI')
  })

  /**
   * Found in Chromium rather than here: a focused input that becomes `disabled` in the same render never emits
   * `blur`, so the detail line went on describing a chip the switch had just blocked and the user had left.
   */
  it('stops describing a chip when a version switch disables it', async () => {
    const { rerender } = renderPicker({ version: 'V26', profiles: [{ profileId: 'pcd-dec' }] })
    await waitFor(() => expect(screen.getByTestId('profile-pcd-dec')).toBeInTheDocument())

    fireEvent.focus(chip('pcd-dec'))
    expect(screen.getByTestId('target-summary')).toHaveTextContent('Communicate PCD Data')

    fireEvent.click(screen.getByTestId('hl7-version-V251'))
    rerender({ version: 'V251', profiles: [] })

    expect(screen.getByTestId('target-summary')).toHaveTextContent('HL7 v2.5.1')
  })

  /**
   * The reason a chip refuses has to reach a keyboard user, and a `title` never does.
   */
  it('gives the detail line the same reason the tooltip carries', async () => {
    await mountPicker({ version: 'V251', profiles: [] })

    fireEvent.focus(chip('pcd-acm'))

    expect(screen.getByTestId('target-summary')).toHaveTextContent(
      'Defined over HL7 v2.6, so it cannot be applied over the selected version.',
    )
    expect(tooltipOf('pcd-acm')).toBe(
      'Defined over HL7 v2.6, so it cannot be applied over the selected version.',
    )
  })

  /**
   * The Settings dialog can be opened before the API is up, and a picker that renders an empty grid there would
   * read as "this build implements no profiles".
   */
  it('says so when the catalogue cannot be loaded, and still offers the version', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {})
    vi.mocked(Api.profileCatalogue).mockRejectedValue(REJECTED_LOADS.answeredWithoutReason.cause)
    const onChange = vi.fn()
    render(<StandardPicker value={V26_ITI} onChange={onChange} />)

    await waitFor(() =>
      expect(
        screen.getByText(
          'The profile catalogue could not be loaded, so no profile can be applied.',
        ),
      ).toBeInTheDocument(),
    )
    expect(screen.queryByTestId('profile-pcd-dec')).not.toBeInTheDocument()

    fireEvent.click(screen.getByTestId('hl7-version-V251'))
    expect(onChange).toHaveBeenCalledWith({
      version: 'V251',
      profiles: [{ profileId: 'iti-common' }],
    })
  })

  /**
   * A backend that is not there and one that answered with its reason are fixed in different places, so the line
   * in the chips' place names which — and the console hears the whole error, which the sentence condenses.
   */
  it.each([
    ['the backend is not answering', REJECTED_LOADS.unreachable],
    ['the backend said why', REJECTED_LOADS.answeredWithReason],
  ])('names the failure when the catalogue cannot be loaded because %s', async (_, load) => {
    const reported = vi.spyOn(console, 'error').mockImplementation(() => {})
    vi.mocked(Api.profileCatalogue).mockRejectedValue(load.cause)
    render(<StandardPicker value={V26_ITI} onChange={vi.fn()} />)

    expect(await screen.findByText(load.says)).toBeInTheDocument()
    expect(screen.queryByText(/The profile catalogue could not be loaded/)).not.toBeInTheDocument()
    expect(reported).toHaveBeenCalledWith(
      '[SynapticLens] loading the profile catalogue failed:',
      load.cause,
    )
  })
})
