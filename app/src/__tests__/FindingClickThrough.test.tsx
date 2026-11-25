import { render, screen, fireEvent, waitFor } from '@testing-library/react'
import { beforeEach, describe, it, expect, vi } from 'vitest'

// Three OBX with an NTE between the first two, so only a per-id occurrence lands on the right row. Resolved
// rather than hanging — unlike MessageSetResult.test.tsx, the viewer *is* the subject here, and the clearing
// behaviour below is not observable until it renders.
const deviceMessage = {
  msgType: 'ORU^R01',
  raw:
    'MSH|^~\\&|App|Fac\rPID|1||X\rOBR|1\r' +
    'OBX|1|NM|first\rNTE|1|P|note\rOBX|2|NM|second\rOBX|3|NM|third',
}

vi.mock('../api/http.js', () => ({
  Api: { templateMessage: vi.fn(() => Promise.resolve(deviceMessage)) },
}))

import MessageSetResult from '../shared/MessageSetResult.jsx'
import { SettingsProvider } from '../settings/SettingsProvider.jsx'
import type { components } from '../api/schema'

type ValidationResult = components['schemas']['ValidationResult']

const finding = (over: Partial<ValidationResult>) =>
  ({
    messageIndex: 0,
    severity: 'Error',
    ruleName: 'MDC-UnknownCode',
    segment: 'OBX',
    segmentOccurrence: 2,
    fieldIndex: 3,
    detail: 'not a term',
    ...over,
  }) as ValidationResult

const renderWith = (results: ValidationResult[]) =>
  render(
    <SettingsProvider>
      <MessageSetResult sourceId="s1" messageCount={3} results={results} version="V26" />
    </SettingsProvider>,
  )

/**
 * The whole path, in one place: a finding's rendered field path is clicked, the message it names opens, and the
 * viewer reveals the segment the occurrence points at.
 *
 * The pieces are covered apart — the resolver in `hl7FieldPath.test.ts`, the control in
 * `ValidationPanel.test.tsx`, the reveal in `MessageViewer.test.tsx` — and each of those would still pass if the
 * wiring between them were wrong. This is the only test that fails when the number is carried but not used.
 */
describe('clicking a finding reveals the segment it names', () => {
  beforeEach(() => {
    // jsdom has no layout engine and so no scrollIntoView. Recorded rather than measured.
    Element.prototype.scrollIntoView = vi.fn()
  })

  it('opens the message and expands the named occurrence', async () => {
    renderWith([finding({ segmentOccurrence: 2 })])

    fireEvent.click(screen.getByRole('button', { name: /OBX\[2\]\.3/ }))

    // The second OBX's value is on screen; its siblings stay collapsed, which is what says the occurrence was
    // used rather than merely passed along.
    await waitFor(() => expect(screen.getByText('second')).toBeInTheDocument())
    expect(screen.queryByText('first')).not.toBeInTheDocument()
    expect(screen.queryByText('third')).not.toBeInTheDocument()
  })

  it('reveals nothing when the same message is opened from the index strip instead', async () => {
    renderWith([finding({ segmentOccurrence: 2 })])

    fireEvent.click(screen.getByRole('button', { name: /OBX\[2\]\.3/ }))
    await waitFor(() => expect(screen.getByText('second')).toBeInTheDocument())

    // Back in through the strip, which says nothing about a segment. Inheriting the last finding's target would
    // be the component inventing intent the operator did not express.
    fireEvent.click(screen.getByTestId('open-message-0'))

    await waitFor(() =>
      expect(screen.queryByRole('button', { current: true })).not.toBeInTheDocument(),
    )
    expect(screen.queryByText('second')).not.toBeInTheDocument()
  })
})
