import { act, render, screen, fireEvent, waitFor } from '@testing-library/react'
import i18n from '../i18n/index.js'
import { describe, it, expect, vi } from 'vitest'
import Landing from '../workspace/Landing.jsx'
import { dismissNotice, getNotices } from '../shared/appNotices.js'
import { WORKSPACE_TYPES } from '../workspace/workspaceTypes.js'
import type {
  LandingSection,
  LandingSectionProvider,
  RecentItem,
} from '../workspace/landingSections.js'

/**
 * Sections are supplied as a fixed fake, never by the real HL7 provider.
 *
 * That is the point rather than test convenience: `Landing` is meant to render whatever a provider hands it and
 * to know nothing about message sets, `.hl7` files, or which workspace suits one. Driving it from a fixture with
 * invented labels and actions is what actually exercises that — pointing it at `recentSources` would let the
 * component quietly depend on HL7 shapes and still pass.
 */
const section = (over: Partial<LandingSection> = {}): LandingSection => ({
  id: 'fake',
  titleKey: 'landing.sections.recentSets',
  items: [],
  error: false,
  ...over,
})

const provider =
  (s: LandingSection | null): LandingSectionProvider =>
  () =>
    Promise.resolve(s)

describe('Landing', () => {
  it('offers each workspace type and opens the chosen one', () => {
    const onOpen = vi.fn()
    render(<Landing onOpen={onOpen} />)

    // A start card per type (description text is unique per card).
    expect(screen.getByText(/Replay HL7 message streams/i)).toBeInTheDocument()
    expect(screen.getByText(/Listen for inbound HL7/i)).toBeInTheDocument()
    // The Analyzer card is gone while the analysis design is worked out.
    expect(screen.queryByText(/Inspect a message set/i)).not.toBeInTheDocument()

    fireEvent.click(screen.getByText(/Listen for inbound HL7/i))
    expect(onOpen).toHaveBeenCalledWith('Receiver')
  })

  /**
   * The footer names the type by its translated name. In English the name and the type id are the same word, so
   * the catalogue is given a different one for the length of the test — that is what tells the two apart.
   */
  it("names each card's type in the reader's language rather than by its id", () => {
    const original = i18n.t('common:types.Validator.name')
    i18n.addResource('en', 'common', 'types.Validator.name', 'Prüfer')
    try {
      render(<Landing onOpen={vi.fn()} layout="cards" />)
      expect(screen.getByText('New Prüfer →')).toBeInTheDocument()
    } finally {
      i18n.addResource('en', 'common', 'types.Validator.name', original)
    }
  })

  /**
   * Guards the drift that once left two cards in a hardcoded three-column grid — now per layout, because the
   * card row is a wide strip on its own and a 2×2 beside the recent panel.
   */
  it('gives the cards the full width when they are the only thing on the page', () => {
    render(<Landing onOpen={vi.fn()} layout="cards" />)

    const grid = screen.getByTestId('landing-grid')
    expect(grid.className).toContain(`sm:grid-cols-${WORKSPACE_TYPES.length}`)
    expect(grid.children).toHaveLength(WORKSPACE_TYPES.length)
  })

  it('folds the cards into two columns once a section shares the row', async () => {
    render(<Landing onOpen={vi.fn()} providers={[provider(section({ items: [row()] }))]} />)

    await waitFor(() =>
      expect(screen.getByTestId('landing-grid').className).toContain('sm:grid-cols-2'),
    )
    expect(screen.getByTestId('landing-grid').children).toHaveLength(WORKSPACE_TYPES.length)
  })

  /**
   * A provider can decline — no library folder configured, say — and the page must not keep a column open for a
   * panel that never arrives. Measured in the browser before this was conditional: the cards sat in 57% of the
   * width with a phantom gap beside them, which is worse than the centred layout this change set out to fix.
   * The class name is the observable part; jsdom has no layout engine, so the geometry itself is a preview check.
   */
  it('spans the cards across the full width when no section arrives', async () => {
    render(<Landing onOpen={vi.fn()} providers={[provider(null)]} />)

    await waitFor(() =>
      expect(screen.getByTestId('landing-grid').className).toContain(
        `sm:grid-cols-${WORKSPACE_TYPES.length}`,
      ),
    )
  })

  it('shows no sections in the cards-only layout, even when providers are given', async () => {
    render(
      <Landing
        onOpen={vi.fn()}
        layout="cards"
        providers={[provider(section({ items: [row()] }))]}
      />,
    )

    await waitFor(() => expect(screen.getByTestId('landing-grid')).toBeInTheDocument())
    expect(screen.queryByText('thing-a')).not.toBeInTheDocument()
  })
})

const row = (): RecentItem => ({
  id: 'item-1',
  label: 'thing-a',
  // Keys and params, never finished text: the page translates each part and joins them.
  detail: [
    { key: 'landing.size.kilobytes', params: { value: 2 } },
    { key: 'landing.age.minutes', params: { count: 5 } },
  ],
  openIn: [
    { type: 'Simulator' as const, labelKey: 'replay', resolve: () => Promise.resolve('src-1') },
    { type: 'Validator' as const, labelKey: 'validate', resolve: () => Promise.resolve('src-1') },
  ],
})

describe('Landing sections', () => {
  /**
   * The objection this whole design answers: a row that just opened *something* did not say what. Each action
   * is its own control, and each opens the type it names — with the id its own resolve produced.
   */
  it('gives every item one labelled action per workspace type that can open it', async () => {
    const onOpen = vi.fn()
    render(<Landing onOpen={onOpen} providers={[provider(section({ items: [row()] }))]} />)

    expect(await screen.findByText('thing-a')).toBeInTheDocument()
    expect(screen.getByTestId('open-Simulator-item-1')).toHaveTextContent('Replay')
    expect(screen.getByTestId('open-Validator-item-1')).toHaveTextContent('Validate')

    fireEvent.click(screen.getByTestId('open-Validator-item-1'))
    await waitFor(() => expect(onOpen).toHaveBeenCalledWith('Validator', 'src-1'))
    expect(onOpen).not.toHaveBeenCalledWith('Simulator', expect.anything())
  })

  it("translates an item's detail parts and joins them", async () => {
    render(<Landing onOpen={vi.fn()} providers={[provider(section({ items: [row()] }))]} />)

    expect(await screen.findByText('2 KB · 5 min ago')).toBeInTheDocument()
  })

  /**
   * A part with no params is a real shape — `recentSources` returns `landing.age.justNow` bare — and the page
   * must translate it rather than show the key.
   */
  it('translates a detail part that carries no params', async () => {
    const item: RecentItem = {
      ...row(),
      detail: [
        { key: 'landing.size.bytes', params: { value: 12 } },
        { key: 'landing.age.justNow' },
      ],
    }
    render(<Landing onOpen={vi.fn()} providers={[provider(section({ items: [item] }))]} />)

    expect(await screen.findByText('12 B · just now')).toBeInTheDocument()
  })

  it('says the section is empty rather than rendering a blank panel', async () => {
    render(<Landing onOpen={vi.fn()} providers={[provider(section({ items: [] }))]} />)

    expect(await screen.findByText(/No message sets yet/i)).toBeInTheDocument()
  })

  /**
   * The one that bites. A provider that could not read its store must not render as "you have nothing" — the
   * empty-collection-as-failure-marker trap in `docs/guidelines/code-review.md`, which the certificate picker
   * shipped for real. The two states must be distinguishable on screen.
   */
  it('reports a section that failed to load as a failure, not as an empty one', async () => {
    render(<Landing onOpen={vi.fn()} providers={[provider(section({ items: [], error: true }))]} />)

    expect(await screen.findByText(/Could not read the message library/i)).toBeInTheDocument()
    expect(screen.queryByText(/No message sets yet/i)).not.toBeInTheDocument()
  })

  it('says why a section failed when its provider knows, in the words a panel would use', async () => {
    // The failure is whatever the provider caught — here a missing folder, which deserves its name rather than
    // the generic "could not read".
    const cause = {
      isAxiosError: true,
      response: { data: { kind: 'LibraryDirNotFound', params: { path: 'D:/gone' } } },
    }
    render(
      <Landing
        onOpen={vi.fn()}
        providers={[provider(section({ items: [], error: true, cause }))]}
      />,
    )

    expect(
      await screen.findByText(/The library folder D:\/gone does not exist/),
    ).toBeInTheDocument()
  })

  it('renders nothing for a provider that declines to contribute', async () => {
    render(<Landing onOpen={vi.fn()} providers={[provider(null)]} />)

    await waitFor(() => expect(screen.getByTestId('landing-grid')).toBeInTheDocument())
    expect(screen.queryByText(/No message sets yet/i)).not.toBeInTheDocument()
    expect(screen.queryByText(/Could not read/i)).not.toBeInTheDocument()
  })

  it('says so when an item cannot be opened, and lets it be tried again', async () => {
    // Opening an item resolves it first — for a file, importing it — and a file deleted since the list was read
    // fails there. Resetting the button without a word would make the click look ignored.
    const failing = {
      ...row(),
      openIn: [
        {
          type: 'Simulator' as const,
          labelKey: 'replay',
          resolve: () => Promise.reject(new Error('The file is gone.')),
        },
      ],
    }
    const onOpen = vi.fn()
    render(<Landing onOpen={onOpen} providers={[provider(section({ items: [failing] }))]} />)

    fireEvent.click(await screen.findByTestId('open-Simulator-item-1'))

    await waitFor(() =>
      expect(getNotices()).toEqual([
        expect.objectContaining({ kind: 'openTabFailed', detail: 'The file is gone.' }),
      ]),
    )
    expect(onOpen).not.toHaveBeenCalled()
    expect(screen.getByTestId('open-Simulator-item-1')).toBeEnabled()
    act(() => {
      for (const notice of getNotices()) dismissNotice(notice.id)
    })
  })
})
