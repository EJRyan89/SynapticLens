import { useState } from 'react'
import { render, screen, fireEvent } from '@testing-library/react'
import { describe, it, expect, vi } from 'vitest'
import { useTabListNavigation, type TabListOrientation } from '../shared/useTabListNavigation.js'

// A real tablist rather than calling the hook bare: the hook moves DOM focus by looking itself up inside the
// enclosing [role="tablist"], so testing it without that markup would exercise none of the part most likely to
// break. State lives here so activation is genuine — a controlled harness would report onActivate while the
// roving tabIndex never actually moved.
function Harness({
  ids,
  initialActive,
  onActivate,
  onClose,
  orientation = 'horizontal',
}: {
  ids: string[]
  initialActive: string
  onActivate?: (id: string) => void
  onClose?: (id: string) => void
  orientation?: TabListOrientation
}) {
  const [activeId, setActiveId] = useState(initialActive)
  const { tabProps } = useTabListNavigation({
    ids,
    activeId,
    onActivate: (id) => {
      setActiveId(id)
      onActivate?.(id)
    },
    onClose,
    orientation,
  })

  return (
    <div role="tablist" aria-label="Test" aria-orientation={orientation}>
      {ids.map((id) => (
        <div key={id} role="tab" aria-selected={id === activeId} {...tabProps(id)}>
          {id}
        </div>
      ))}
    </div>
  )
}

const ids = ['one', 'two', 'three']
const tab = (name: string) => screen.getByRole('tab', { name })
const tabIndexes = () => screen.getAllByRole('tab').map((t) => t.getAttribute('tabindex'))

describe('useTabListNavigation', () => {
  it('gives the strip a single tab stop (roving tabIndex)', () => {
    render(<Harness ids={ids} initialActive="two" />)
    // Exactly one 0 — this is what stops Tab walking through every tab in turn.
    expect(tabIndexes()).toEqual(['-1', '0', '-1'])
  })

  it('moves the tab stop with the selection', () => {
    render(<Harness ids={ids} initialActive="one" />)
    fireEvent.keyDown(tab('one'), { key: 'ArrowRight' })
    expect(tabIndexes()).toEqual(['-1', '0', '-1'])
  })

  it('arrows move, activate, and carry focus with them', () => {
    const onActivate = vi.fn()
    render(<Harness ids={ids} initialActive="one" onActivate={onActivate} />)

    fireEvent.keyDown(tab('one'), { key: 'ArrowRight' })
    expect(onActivate).toHaveBeenCalledWith('two')
    // Focus must follow, or the next arrow press would fire from the old element.
    expect(document.activeElement).toBe(tab('two'))
  })

  it('wraps in both directions', () => {
    const onActivate = vi.fn()
    render(<Harness ids={ids} initialActive="three" onActivate={onActivate} />)

    fireEvent.keyDown(tab('three'), { key: 'ArrowRight' })
    expect(onActivate).toHaveBeenLastCalledWith('one')

    fireEvent.keyDown(tab('one'), { key: 'ArrowLeft' })
    expect(onActivate).toHaveBeenLastCalledWith('three')
  })

  it('jumps to the ends with Home and End', () => {
    const onActivate = vi.fn()
    render(<Harness ids={ids} initialActive="two" onActivate={onActivate} />)

    fireEvent.keyDown(tab('two'), { key: 'End' })
    expect(onActivate).toHaveBeenLastCalledWith('three')

    fireEvent.keyDown(tab('three'), { key: 'Home' })
    expect(onActivate).toHaveBeenLastCalledWith('one')
  })

  it('uses the axis it was told to, and ignores the other one', () => {
    const onActivate = vi.fn()
    render(<Harness ids={ids} initialActive="one" onActivate={onActivate} orientation="vertical" />)

    fireEvent.keyDown(tab('one'), { key: 'ArrowDown' })
    expect(onActivate).toHaveBeenLastCalledWith('two')

    // A vertical strip must not also answer to left/right, or a horizontal strip nested near it would fight it.
    fireEvent.keyDown(tab('two'), { key: 'ArrowRight' })
    expect(onActivate).toHaveBeenCalledTimes(1)
  })

  it('activates on Enter and Space', () => {
    const onActivate = vi.fn()
    render(<Harness ids={ids} initialActive="one" onActivate={onActivate} />)

    fireEvent.keyDown(tab('three'), { key: 'Enter' })
    expect(onActivate).toHaveBeenLastCalledWith('three')

    fireEvent.keyDown(tab('two'), { key: ' ' })
    expect(onActivate).toHaveBeenLastCalledWith('two')
  })

  it('closes with Delete, reporting the tab the key came from', () => {
    const onClose = vi.fn()
    render(<Harness ids={ids} initialActive="one" onClose={onClose} />)

    // Not the active tab — the key acts on where focus is, which is the whole point of a roving strip.
    fireEvent.keyDown(tab('three'), { key: 'Delete' })
    expect(onClose).toHaveBeenCalledWith('three')
  })

  it('leaves Delete alone when the strip has no close behaviour', () => {
    // The settings strips are not closable; swallowing Delete there would break typing in any nested field.
    const { container } = render(<Harness ids={ids} initialActive="one" />)
    const event = new KeyboardEvent('keydown', { key: 'Delete', bubbles: true, cancelable: true })
    tab('one').dispatchEvent(event)

    expect(event.defaultPrevented).toBe(false)
    expect(container.querySelectorAll('[role="tab"]')).toHaveLength(3)
  })
})
