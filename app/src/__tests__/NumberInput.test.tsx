import { useState } from 'react'
import { render, screen, fireEvent } from '@testing-library/react'
import { describe, it, expect, vi } from 'vitest'
import { NumberInput } from '../shared/ui/index.js'

/** A controlled host, as every caller is: the committed number lives in the parent's state. */
function Host({ initial, onCommit }: { initial: number; onCommit?: (n: number) => void }) {
  const [value, setValue] = useState(initial)
  return (
    <>
      <NumberInput
        aria-label="Rate"
        value={value}
        onValueChange={(n) => {
          setValue(n)
          onCommit?.(n)
        }}
      />
      <output data-testid="committed">{value}</output>
      <button onClick={() => setValue(7)}>external</button>
    </>
  )
}

/** Type `text` one keystroke at a time, the way a person does — each prefix is a separate change event. */
const typeInto = (input: HTMLElement, text: string) => {
  for (let i = 1; i <= text.length; i++) {
    fireEvent.change(input, { target: { value: text.slice(0, i) } })
  }
}

describe('NumberInput', () => {
  /**
   * The bug this primitive exists for: `parseFloat(v) || 1` rewrote the momentarily-zero `0` of `0.5` to `1`,
   * so typing `0.5` produced `10.5`. Every prefix of what is being typed has to survive its own change event.
   */
  it('keeps a fractional value below one exactly as typed', () => {
    render(<Host initial={1} />)
    const input = screen.getByLabelText('Rate')

    fireEvent.change(input, { target: { value: '' } })
    fireEvent.change(input, { target: { value: '0' } })
    expect(input).toHaveValue(0)

    typeInto(input, '0.5')
    expect(input).toHaveValue(0.5)
    expect(screen.getByTestId('committed')).toHaveTextContent('0.5')
  })

  it('commits zero rather than substituting a default for it', () => {
    const onCommit = vi.fn()
    render(<Host initial={3} onCommit={onCommit} />)

    fireEvent.change(screen.getByLabelText('Rate'), { target: { value: '0' } })

    expect(onCommit).toHaveBeenLastCalledWith(0)
  })

  it('leaves the committed value alone while the field is empty, and restores it on blur', () => {
    const onCommit = vi.fn()
    render(<Host initial={4} onCommit={onCommit} />)
    const input = screen.getByLabelText('Rate')

    fireEvent.change(input, { target: { value: '' } })
    expect(input).toHaveValue(null)
    expect(onCommit).not.toHaveBeenCalled()

    fireEvent.blur(input)
    expect(input).toHaveValue(4)
    expect(screen.getByTestId('committed')).toHaveTextContent('4')
  })

  it('follows a value the parent changes on its own', () => {
    render(<Host initial={2} />)

    fireEvent.click(screen.getByRole('button', { name: 'external' }))

    expect(screen.getByLabelText('Rate')).toHaveValue(7)
  })
})

/** The optional shape: an empty field is a value of its own — "no limit", "the default" — committed as null. */
function OptionalHost({ initial }: { initial: number | null }) {
  const [value, setValue] = useState<number | null>(initial)
  return (
    <>
      <NumberInput optional aria-label="Limit" value={value} onValueChange={setValue} />
      <output data-testid="committed">{value === null ? 'none' : value}</output>
      <button onClick={() => setValue(null)}>clear</button>
      <button onClick={() => setValue(9)}>nine</button>
    </>
  )
}

describe('NumberInput optional', () => {
  it('starts empty for null and commits each prefix as typed', () => {
    render(<OptionalHost initial={null} />)
    const input = screen.getByLabelText('Limit')
    expect(input).toHaveValue(null)

    typeInto(input, '0.5')

    expect(input).toHaveValue(0.5)
    expect(screen.getByTestId('committed')).toHaveTextContent('0.5')
  })

  it('commits null when the field is emptied, and keeps it empty on blur', () => {
    render(<OptionalHost initial={4} />)
    const input = screen.getByLabelText('Limit')

    fireEvent.change(input, { target: { value: '' } })
    expect(screen.getByTestId('committed')).toHaveTextContent('none')

    fireEvent.blur(input)
    expect(input).toHaveValue(null)
  })

  it('follows the parent between a number and null', () => {
    render(<OptionalHost initial={3} />)
    const input = screen.getByLabelText('Limit')

    fireEvent.click(screen.getByRole('button', { name: 'clear' }))
    expect(input).toHaveValue(null)

    fireEvent.click(screen.getByRole('button', { name: 'nine' }))
    expect(input).toHaveValue(9)
  })
})
