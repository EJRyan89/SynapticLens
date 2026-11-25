import { render, screen, fireEvent } from '@testing-library/react'
import { describe, it, expect, vi } from 'vitest'
import ValidationPanel from '../shared/ValidationPanel.jsx'
import type { components } from '../api/schema'

type ValidationResult = components['schemas']['ValidationResult']

const result = (over: Partial<ValidationResult>): ValidationResult =>
  ({
    messageIndex: 0,
    severity: 'Error',
    ruleName: 'TS-DataType',
    segment: 'MSH',
    segmentOccurrence: 1,
    fieldIndex: null,
    detail: '',
    ...over,
  }) as ValidationResult

describe('ValidationPanel', () => {
  it('renders a field reference in dot form by default, matching the parsed viewer', () => {
    render(<ValidationPanel results={[result({ segment: 'MSH', fieldIndex: 7 })]} />)
    expect(screen.getByText('MSH.7')).toBeInTheDocument()
    expect(screen.queryByText('MSH-7')).not.toBeInTheDocument()
  })

  it('renders a field reference in dash form when so configured', () => {
    render(
      <ValidationPanel results={[result({ segment: 'MSH', fieldIndex: 7 })]} notation="dash" />,
    )
    expect(screen.getByText('MSH-7')).toBeInTheDocument()
    expect(screen.queryByText('MSH.7')).not.toBeInTheDocument()
  })

  it('shows the bare segment when there is no field index', () => {
    render(<ValidationPanel results={[result({ segment: 'PID', fieldIndex: null })]} />)
    expect(screen.getByText('PID')).toBeInTheDocument()
  })

  it('offers the path as a control that leads to the segment, carrying the finding', () => {
    const onSelectFinding = vi.fn()
    const finding = result({ segment: 'OBX', segmentOccurrence: 3, fieldIndex: 3 })
    render(<ValidationPanel results={[finding]} onSelectFinding={onSelectFinding} />)

    fireEvent.click(screen.getByRole('button', { name: /OBX\[3\]\.3/ }))
    expect(onSelectFinding).toHaveBeenCalledWith(finding)
  })

  it('leaves the path as plain text where there is no occurrence to lead to', () => {
    // A segment reported *missing* names none, and a message that lacks it has nothing to reveal.
    render(
      <ValidationPanel
        results={[result({ segment: 'PV1', segmentOccurrence: null, fieldIndex: null })]}
        onSelectFinding={vi.fn()}
      />,
    )

    expect(screen.getByText('PV1')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /PV1/ })).not.toBeInTheDocument()
  })

  it('leaves the path as plain text when no handler is given', () => {
    // The live-stream feed passes none; its rows are already the way into a message.
    render(<ValidationPanel results={[result({ segment: 'OBX', segmentOccurrence: 2 })]} />)
    expect(screen.queryByRole('button', { name: /OBX/ })).not.toBeInTheDocument()
  })

  it('tells apart findings that differ only by which segment they are about', () => {
    // The defect this panel had: one repeated across an observation list rendered as identical rows. A device
    // message carries twenty or more OBX, so the row has to say which one.
    render(
      <ValidationPanel
        results={[
          result({ segment: 'OBX', segmentOccurrence: 1, fieldIndex: 3, detail: 'same' }),
          result({ segment: 'OBX', segmentOccurrence: 2, fieldIndex: 3, detail: 'same' }),
          result({ segment: 'OBX', segmentOccurrence: 3, fieldIndex: 3, detail: 'same' }),
        ]}
      />,
    )

    // The first stays unmarked — it is the first OBX, which is what a bare path already meant.
    expect(screen.getByText('OBX.3')).toBeInTheDocument()
    expect(screen.getByText('OBX[2].3')).toBeInTheDocument()
    expect(screen.getByText('OBX[3].3')).toBeInTheDocument()
  })

  it('does not colour a zero count as a failure', () => {
    // A clean Generator result is the common case, and "0 errors" in red reads as the opposite of what it says.
    render(<ValidationPanel results={[]} />)

    expect(screen.getByText('0 errors')).toHaveClass('text-muted')
    expect(screen.getByText('0 errors')).not.toHaveClass('text-err')
    expect(screen.getByText('0 warnings')).toHaveClass('text-muted')
    expect(screen.getByText('0 warnings')).not.toHaveClass('text-warn')
  })

  it('colours a count by its severity once there is something to count', () => {
    render(
      <ValidationPanel
        results={[result({ severity: 'Error' }), result({ severity: 'Warning' })]}
      />,
    )

    expect(screen.getByText('1 error')).toHaveClass('text-err')
    expect(screen.getByText('1 warning')).toHaveClass('text-warn')
  })

  it('numbers messages from one, while handing back the zero-based index', () => {
    const onSelectMessage = vi.fn()
    render(
      <ValidationPanel results={[result({ messageIndex: 0 })]} onSelectMessage={onSelectMessage} />,
    )

    fireEvent.click(screen.getByRole('button', { name: '#1' }))
    expect(onSelectMessage).toHaveBeenCalledWith(0)
    expect(screen.queryByText('#0')).not.toBeInTheDocument()
  })

  it('numbers messages from one where the index is plain text', () => {
    render(<ValidationPanel results={[result({ messageIndex: 4 })]} />)
    expect(screen.getByText('#5')).toBeInTheDocument()
  })
})
