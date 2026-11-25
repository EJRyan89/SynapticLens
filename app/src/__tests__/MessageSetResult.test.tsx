import { render, screen, fireEvent } from '@testing-library/react'
import { describe, it, expect, vi } from 'vitest'

// Never resolves. The message viewer is not the subject here, and nothing below opens a message — this exists
// only so the module can be imported without reaching a real backend.
vi.mock('../api/http.js', () => ({
  Api: { templateMessage: vi.fn(() => new Promise(() => {})) },
}))

import { Api } from '../api/http.js'
import MessageSetResult from '../shared/MessageSetResult.jsx'
import { SettingsProvider } from '../settings/SettingsProvider.jsx'
import type { components } from '../api/schema'

type TargetWarning = components['schemas']['TargetWarning']

/**
 * The cap, written out rather than imported from the component under test.
 *
 * Importing `INDEX_STRIP_CAP` would make this pass for whatever the value became, which pins nothing — the
 * tautological-contract trap in `docs/guidelines/code-review.md`. Changing the cap should require changing this
 * number too, deliberately.
 */
const CAP = 100

const renderSet = (messageCount: number, indices?: number[]) =>
  render(
    <SettingsProvider>
      <MessageSetResult
        sourceId="s1"
        messageCount={messageCount}
        results={[]}
        version="V26"
        indices={indices}
      />
    </SettingsProvider>,
  )

const strip = () => screen.queryAllByTestId(/^open-message-\d+$/)

describe('MessageSetResult — the index strip is bounded', () => {
  /**
   * One button per message is fine for a capture and ruinous for a generated set, which is however many the
   * operator asked for. The boundary either side of the cap is the part a single sample would not pin: a `>`
   * where a `>=` belongs, or a cap applied to the wrong quantity, both survive "250 renders 100".
   */
  it.each([
    [0, 0],
    [1, 1],
    [CAP - 1, CAP - 1],
    [CAP, CAP],
    [CAP + 1, CAP],
    [250, CAP],
    [5000, CAP],
  ])('renders %i messages as %i buttons', (messageCount, expected) => {
    renderSet(messageCount)

    expect(strip()).toHaveLength(expected)
  })

  it('numbers the buttons from zero without gaps', () => {
    renderSet(250)

    expect(screen.getByTestId('open-message-0')).toBeInTheDocument()
    expect(screen.getByTestId(`open-message-${CAP - 1}`)).toBeInTheDocument()
    expect(screen.queryByTestId(`open-message-${CAP}`)).not.toBeInTheDocument()
  })

  /**
   * A silently truncated list is worse than a long one — the operator would read "these are the messages" and be
   * wrong. Capping is only acceptable because the panel says it is capped.
   */
  it('says so when it truncates, and does not when it has not', () => {
    const { unmount } = renderSet(250)
    expect(screen.getByText('Open message — first 100 of 250')).toBeInTheDocument()
    unmount()

    renderSet(CAP)
    expect(screen.getByText('Open message')).toBeInTheDocument()
    expect(screen.queryByText(/first/)).not.toBeInTheDocument()
  })
})

/**
 * The strip can be given an explicit set of indices — how the Validator narrows it to one device's messages.
 *
 * The indices are *absolute positions in the source*, not a 0..n renumbering, because that is what the message
 * endpoint takes and what a finding names. Renumbering them would be the position-versus-identity confusion the
 * backend guard exists to stop, reintroduced in the UI.
 */
describe('MessageSetResult — a narrowed index strip', () => {
  it('offers exactly the indices it was given, in order', () => {
    renderSet(10, [2, 5, 9])

    expect(strip().map((b) => b.getAttribute('data-testid'))).toEqual([
      'open-message-2',
      'open-message-5',
      'open-message-9',
    ])
  })

  it('labels each button with its one-based number, keeping the position in its id', () => {
    // What a person reads is one-based; what the id, the click and the message endpoint carry stays the position.
    renderSet(10, [2, 5, 9])

    expect(strip().map((b) => b.textContent)).toEqual(['#3', '#6', '#10'])
  })

  it('leaves the strip unnarrowed when given no indices', () => {
    renderSet(4)

    expect(strip().map((b) => b.getAttribute('data-testid'))).toEqual([
      'open-message-0',
      'open-message-1',
      'open-message-2',
      'open-message-3',
    ])
  })

  it('still caps a narrowed strip, and says so against the narrowed total', () => {
    renderSet(
      5000,
      Array.from({ length: 250 }, (_, i) => i * 2),
    )

    expect(strip()).toHaveLength(CAP)
    expect(screen.getByText('Open message — first 100 of 250')).toBeInTheDocument()
  })

  it('counts the narrowed set as what was checked', () => {
    renderSet(10, [2, 5, 9])

    expect(screen.getByText('3 messages checked')).toBeInTheDocument()
  })
})

/**
 * The verdict says what the target could not deliver.
 *
 * The panel is silent for a target honoured in full — a notice that is always there is one the eye stops reading,
 * which costs exactly the case it exists for. What it must never do is stay silent when the backend *did* report
 * a shortfall: that is the original defect, moved from the API into the UI.
 */
describe('MessageSetResult — an unhonoured conformance target', () => {
  const renderWith = (warnings: TargetWarning[]) =>
    render(
      <SettingsProvider>
        <MessageSetResult
          sourceId="s1"
          messageCount={1}
          results={[]}
          version="V26"
          targetWarnings={warnings}
        />
      </SettingsProvider>,
    )

  it('says nothing when every part of the target was honoured', () => {
    renderWith([])

    expect(screen.queryByTestId('target-warnings')).not.toBeInTheDocument()
  })

  it('names the profile the build does not implement', () => {
    renderWith([{ kind: 'UnknownProfile', subject: 'pcd-not-a-profile', withinProfile: null }])

    expect(screen.getByTestId('target-warnings')).toHaveTextContent(
      'Profile "pcd-not-a-profile" is not implemented in this build',
    )
  })

  /**
   * A module warning has to name its host profile: several applied profiles can each carry modules, so "wcm was
   * not applied" without saying where leaves the reader with nothing to go and fix.
   */
  it('names both the module and the profile that carried it', () => {
    renderWith([{ kind: 'ModuleNotHostedByProfile', subject: 'wcm', withinProfile: 'pcd-common' }])

    const block = screen.getByTestId('target-warnings')
    expect(block).toHaveTextContent('"wcm"')
    expect(block).toHaveTextContent('pcd-common')
  })

  it('lists every unhonoured part rather than only the first', () => {
    renderWith([
      { kind: 'UnknownProfile', subject: 'pcd-not-a-profile', withinProfile: null },
      { kind: 'UnknownContentModule', subject: 'not-a-module', withinProfile: 'pcd-acm' },
    ])

    expect(screen.getAllByRole('listitem')).toHaveLength(2)
  })
})

/**
 * Which message is open can be driven from outside — how the Validator's timing panel opens the message before
 * an outlier gap, from a control that lives above this component rather than inside it.
 *
 * Both modes are pinned because a half-converted controlled component is the classic bug here: it keeps its own
 * state *and* accepts the prop, and the two disagree the moment either changes. The Generator passes neither
 * prop, so the uncontrolled path staying exactly as it was is what keeps that tab untouched.
 */
describe('MessageSetResult — who owns the open message', () => {
  it('keeps its own state when no open index is supplied', () => {
    render(
      <SettingsProvider>
        <MessageSetResult sourceId="s1" messageCount={3} results={[]} version="V26" />
      </SettingsProvider>,
    )

    fireEvent.click(screen.getByTestId('open-message-2'))

    expect(screen.getByTestId('open-message-2')).toHaveAttribute('aria-pressed', 'true')
  })

  it('shows the message it is told to when the open index is supplied', () => {
    render(
      <SettingsProvider>
        <MessageSetResult
          sourceId="s1"
          messageCount={3}
          results={[]}
          version="V26"
          openIndex={1}
          onOpenIndex={() => {}}
        />
      </SettingsProvider>,
    )

    expect(screen.getByTestId('open-message-1')).toHaveAttribute('aria-pressed', 'true')
    expect(screen.getByTestId('open-message-2')).toHaveAttribute('aria-pressed', 'false')
  })

  /**
   * A controlled component must not move on its own. If clicking still set internal state, the strip would show
   * the click while the owner above believed something else — the desync this pair of tests exists to catch.
   */
  it('reports clicks upward instead of moving itself when controlled', () => {
    const onOpenIndex = vi.fn()
    render(
      <SettingsProvider>
        <MessageSetResult
          sourceId="s1"
          messageCount={3}
          results={[]}
          version="V26"
          openIndex={1}
          onOpenIndex={onOpenIndex}
        />
      </SettingsProvider>,
    )

    fireEvent.click(screen.getByTestId('open-message-2'))

    expect(onOpenIndex).toHaveBeenCalledWith(2)
    expect(screen.getByTestId('open-message-1')).toHaveAttribute('aria-pressed', 'true')
    expect(screen.getByTestId('open-message-2')).toHaveAttribute('aria-pressed', 'false')
  })
})

/**
 * Closing the viewer and clearing the choice when a message will not load makes the click look ignored. So the
 * choice stays, and the reason takes the viewer's place until it is dismissed.
 */
describe('MessageSetResult — a message that will not load', () => {
  it('keeps the choice and says why, until dismissed', async () => {
    vi.mocked(Api.templateMessage).mockRejectedValueOnce({
      isAxiosError: true,
      response: { data: { kind: 'UnknownSource', params: { id: 's1' } } },
    })
    renderSet(3)

    fireEvent.click(screen.getByTestId('open-message-1'))

    expect(await screen.findByRole('alert')).toHaveTextContent('s1')
    expect(screen.getByTestId('open-message-1')).toHaveAttribute('aria-pressed', 'true')

    fireEvent.click(screen.getByRole('button', { name: 'Dismiss' }))
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(screen.getByTestId('open-message-1')).toHaveAttribute('aria-pressed', 'false')
  })
})

describe('MessageSetResult — a finding leads to its segment', () => {
  const finding = {
    messageIndex: 2,
    severity: 'Error',
    ruleName: 'MDC-UnknownCode',
    segment: 'OBX',
    segmentOccurrence: 3,
    fieldIndex: 3,
    detail: 'not a term',
  } as unknown as components['schemas']['ValidationResult']

  /**
   * The two halves meet here: the panel offers the path as a control, and this component has to turn that into
   * both "open message 2" and "reveal its third OBX". The viewer never renders in this suite — its message fetch
   * is stubbed to hang — so the assertion is on what a *controlled* owner is told, which is the one part
   * observable without a backend.
   */
  it('opens the message the finding is about when its path is clicked', () => {
    const onOpenIndex = vi.fn()
    render(
      <SettingsProvider>
        <MessageSetResult
          sourceId="s1"
          messageCount={5}
          results={[finding]}
          version="V26"
          openIndex={null}
          onOpenIndex={onOpenIndex}
        />
      </SettingsProvider>,
    )

    fireEvent.click(screen.getByRole('button', { name: /OBX\[3\]\.3/ }))

    expect(onOpenIndex).toHaveBeenCalledWith(2)
  })
})
