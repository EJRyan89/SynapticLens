import { render, screen, fireEvent } from '@testing-library/react'
import { afterEach, beforeEach, describe, it, expect, vi } from 'vitest'
import TabBar from '../workspace/TabBar.jsx'
import i18n from '../i18n/index.js'
import type { WorkspaceTab } from '../workspace/workspaceContext.js'

const tabs: WorkspaceTab[] = [
  { workspaceId: 'a', type: 'Simulator', displayName: 'Sim 1' },
  { workspaceId: 'b', type: 'Receiver', displayName: 'Recv 1' },
]

describe('TabBar (workspace tabs)', () => {
  it('renders tabs with type badges and opens the new-tab menu', () => {
    const onOpen = vi.fn()
    render(
      <TabBar
        tabs={tabs}
        activeId="a"
        onSelect={() => {}}
        onRename={() => {}}
        onClose={() => {}}
        onOpen={onOpen}
      />,
    )

    expect(screen.getByText('Sim 1')).toBeInTheDocument()
    expect(screen.getByText('Recv 1')).toBeInTheDocument()
    expect(screen.getByTestId('type-badge-Simulator')).toBeInTheDocument() // type badge

    fireEvent.click(screen.getByTestId('new-tab'))
    fireEvent.click(screen.getByText('New Receiver'))
    expect(onOpen).toHaveBeenCalledWith('Receiver')
  })

  it("names each type in the new-tab menu in the reader's language rather than by its id", () => {
    // The name and the id are the same English word, so the catalogue is given another for this test alone.
    const original = i18n.t('common:types.Generator.name')
    i18n.addResource('en', 'common', 'types.Generator.name', 'Erzeuger')
    try {
      render(
        <TabBar
          tabs={tabs}
          activeId="a"
          onSelect={() => {}}
          onRename={() => {}}
          onClose={() => {}}
          onOpen={vi.fn()}
        />,
      )
      fireEvent.click(screen.getByTestId('new-tab'))
      expect(screen.getByRole('button', { name: 'New Erzeuger' })).toBeInTheDocument()
    } finally {
      i18n.addResource('en', 'common', 'types.Generator.name', original)
    }
  })

  it('close button invokes onClose with the tab id', () => {
    const onClose = vi.fn()
    render(
      <TabBar
        tabs={tabs}
        activeId="a"
        onSelect={() => {}}
        onRename={() => {}}
        onClose={onClose}
        onOpen={() => {}}
      />,
    )
    fireEvent.click(screen.getAllByTestId('tab-close')[0])
    expect(onClose).toHaveBeenCalledWith('a')
  })

  it('icon-only controls expose a hover tooltip (title)', () => {
    render(
      <TabBar
        tabs={tabs}
        activeId="a"
        onSelect={() => {}}
        onRename={() => {}}
        onClose={() => {}}
        onOpen={() => {}}
      />,
    )
    // Every icon-only button carries a title so its purpose is discoverable on hover, not only to a screen reader.
    expect(screen.getAllByTestId('tab-close')[0]).toHaveAttribute('title')
    expect(screen.getByTestId('new-tab')).toHaveAttribute('title')
  })

  it('double-click enables rename and commits on Enter', () => {
    const onRename = vi.fn()
    render(
      <TabBar
        tabs={tabs}
        activeId="a"
        onSelect={() => {}}
        onRename={onRename}
        onClose={() => {}}
        onOpen={() => {}}
      />,
    )
    fireEvent.doubleClick(screen.getByText('Sim 1'))
    const input = screen.getByTestId('tab-rename')
    fireEvent.change(input, { target: { value: 'Renamed' } })
    fireEvent.keyDown(input, { key: 'Enter' })
    expect(onRename).toHaveBeenCalledWith('a', 'Renamed')
  })

  it('is a tablist whose tabs point at their panels', () => {
    render(
      <TabBar
        tabs={tabs}
        activeId="a"
        onSelect={() => {}}
        onRename={() => {}}
        onClose={() => {}}
        onOpen={() => {}}
      />,
    )
    // role="tab" without a tablist parent is invalid ARIA — the children were orphaned before this.
    expect(screen.getByRole('tablist')).toBeInTheDocument()
    const [first] = screen.getAllByRole('tab')
    expect(first).toHaveAttribute('id', 'tab-a')
    expect(first).toHaveAttribute('aria-controls', 'panel-a')
  })

  it('is reachable by keyboard: one tab stop, arrows to move', () => {
    const onSelect = vi.fn()
    render(
      <TabBar
        tabs={tabs}
        activeId="a"
        onSelect={onSelect}
        onRename={() => {}}
        onClose={() => {}}
        onOpen={() => {}}
      />,
    )
    expect(screen.getAllByRole('tab').map((t) => t.getAttribute('tabindex'))).toEqual(['0', '-1'])

    fireEvent.keyDown(screen.getAllByRole('tab')[0], { key: 'ArrowRight' })
    expect(onSelect).toHaveBeenCalledWith('b')
  })

  it('closes the focused tab with Delete', () => {
    const onClose = vi.fn()
    render(
      <TabBar
        tabs={tabs}
        activeId="a"
        onSelect={() => {}}
        onRename={() => {}}
        onClose={onClose}
        onOpen={() => {}}
      />,
    )
    fireEvent.keyDown(screen.getAllByRole('tab')[1], { key: 'Delete' })
    expect(onClose).toHaveBeenCalledWith('b')
  })

  it('keeps the close button out of the tab order', () => {
    render(
      <TabBar
        tabs={tabs}
        activeId="a"
        onSelect={() => {}}
        onRename={() => {}}
        onClose={() => {}}
        onOpen={() => {}}
      />,
    )
    // A roving strip is meant to be one Tab stop; a tabbable × per tab would double the stops. Delete is the
    // keyboard route to closing, and the button stays fully usable by mouse.
    expect(screen.getAllByTestId('tab-close')[0]).toHaveAttribute('tabindex', '-1')
  })

  it('focuses the rename box when it appears', () => {
    render(
      <TabBar
        tabs={tabs}
        activeId="a"
        onSelect={() => {}}
        onRename={() => {}}
        onClose={() => {}}
        onOpen={() => {}}
      />,
    )
    fireEvent.doubleClick(screen.getByText('Sim 1'))
    expect(document.activeElement).toBe(screen.getByTestId('tab-rename'))
  })

  it('does not close the tab when Delete is pressed while renaming it', () => {
    const onClose = vi.fn()
    render(
      <TabBar
        tabs={tabs}
        activeId="a"
        onSelect={() => {}}
        onRename={() => {}}
        onClose={onClose}
        onOpen={() => {}}
      />,
    )
    fireEvent.doubleClick(screen.getByText('Sim 1'))
    // The rename box sits beside the tab, never inside it, so its keystrokes cannot reach the tab's Delete
    // handler. Were it moved back inside, deleting a character while renaming would destroy the tab being
    // renamed — a bug that passes every gate and only shows up in someone's hands.
    fireEvent.keyDown(screen.getByTestId('tab-rename'), { key: 'Delete' })
    expect(onClose).not.toHaveBeenCalled()
  })

  // A tab is one control to assistive technology, so nothing interactive may sit inside it: a button within a
  // role="tab" is announced as part of the tab and cannot be reached on its own (axe: nested-interactive).
  it('holds no other control inside a tab, renaming included', () => {
    render(
      <TabBar
        tabs={tabs}
        activeId="a"
        onSelect={() => {}}
        onRename={() => {}}
        onClose={() => {}}
        onOpen={() => {}}
      />,
    )
    const interactive = 'button, input, select, textarea, a[href], [tabindex]'
    for (const tab of screen.getAllByRole('tab')) {
      expect(tab.querySelectorAll(interactive)).toHaveLength(0)
    }

    fireEvent.doubleClick(screen.getByText('Sim 1'))
    expect(screen.getAllByRole('tab')[0].contains(screen.getByTestId('tab-rename'))).toBe(false)
  })

  it('hides the mouse-only close button from assistive technology and names the keys instead', () => {
    render(
      <TabBar
        tabs={tabs}
        activeId="a"
        onSelect={() => {}}
        onRename={() => {}}
        onClose={() => {}}
        onOpen={() => {}}
      />,
    )
    expect(screen.getAllByTestId('tab-close')[0]).toHaveAttribute('aria-hidden', 'true')
    expect(screen.getAllByRole('tab')[0]).toHaveAttribute('aria-keyshortcuts', 'Delete F2')
  })

  it('renames the focused tab with F2, and Enter puts focus back on the tab', () => {
    const onRename = vi.fn()
    render(
      <TabBar
        tabs={tabs}
        activeId="a"
        onSelect={() => {}}
        onRename={onRename}
        onClose={() => {}}
        onOpen={() => {}}
      />,
    )
    const tab = screen.getAllByRole('tab')[0]
    tab.focus()
    fireEvent.keyDown(tab, { key: 'F2' })

    const box = screen.getByTestId('tab-rename')
    expect(document.activeElement).toBe(box)
    fireEvent.change(box, { target: { value: 'Renamed' } })
    fireEvent.keyDown(box, { key: 'Enter' })

    expect(onRename).toHaveBeenCalledWith('a', 'Renamed')
    expect(document.activeElement).toBe(screen.getAllByRole('tab')[0])
  })

  it('cancels a rename with Escape, keeping the name and returning focus to the tab', () => {
    const onRename = vi.fn()
    render(
      <TabBar
        tabs={tabs}
        activeId="a"
        onSelect={() => {}}
        onRename={onRename}
        onClose={() => {}}
        onOpen={() => {}}
      />,
    )
    const tab = screen.getAllByRole('tab')[0]
    tab.focus()
    fireEvent.keyDown(tab, { key: 'F2' })
    const box = screen.getByTestId('tab-rename')
    fireEvent.change(box, { target: { value: 'Abandoned' } })
    fireEvent.keyDown(box, { key: 'Escape' })

    expect(onRename).not.toHaveBeenCalled()
    expect(screen.queryByTestId('tab-rename')).toBeNull()
    expect(document.activeElement).toBe(screen.getAllByRole('tab')[0])
  })

  it('says whether the new-tab menu is open, and Escape closes it back onto ＋', () => {
    render(
      <TabBar
        tabs={tabs}
        activeId="a"
        onSelect={() => {}}
        onRename={() => {}}
        onClose={() => {}}
        onOpen={() => {}}
      />,
    )
    const plus = screen.getByTestId('new-tab')
    expect(plus).toHaveAttribute('aria-expanded', 'false')

    fireEvent.click(plus)
    expect(plus).toHaveAttribute('aria-expanded', 'true')
    const item = screen.getByRole('button', { name: 'New Receiver' })
    item.focus()
    fireEvent.keyDown(item, { key: 'Escape' })

    expect(screen.queryByRole('button', { name: 'New Receiver' })).toBeNull()
    expect(plus).toHaveAttribute('aria-expanded', 'false')
    expect(document.activeElement).toBe(plus)
  })

  it('settings gear invokes onOpenSettings', () => {
    const onOpenSettings = vi.fn()
    render(
      <TabBar
        tabs={tabs}
        activeId="a"
        onSelect={() => {}}
        onRename={() => {}}
        onClose={() => {}}
        onOpen={() => {}}
        onOpenSettings={onOpenSettings}
      />,
    )
    fireEvent.click(screen.getByTestId('open-settings'))
    expect(onOpenSettings).toHaveBeenCalled()
  })
})

/**
 * Many tabs in a narrow window. The strip shrinks its tabs and then scrolls, so ＋ and ⚙ stay reachable — which
 * only a layout engine can show, so that half is the `tab-bar-overflow` smoke flow. What jsdom can check is the
 * two things the layout relies on: a truncated label loses no information, and the tab being worked on is scrolled
 * to rather than left off the end of the strip.
 */
describe('TabBar (overflow)', () => {
  const many: WorkspaceTab[] = [
    ...tabs,
    { workspaceId: 'c', type: 'Generator', displayName: 'A name long enough to be truncated' },
  ]

  // jsdom has no layout, so scrollIntoView does not exist on the prototype. Stubbed to record the call, and
  // removed afterwards so no later test inherits a method jsdom does not have.
  beforeEach(() => {
    Element.prototype.scrollIntoView = vi.fn()
  })
  afterEach(() => {
    delete (Element.prototype as Partial<Element>).scrollIntoView
    vi.restoreAllMocks()
  })

  const renderBar = (activeId: string) => (
    <TabBar
      tabs={many}
      activeId={activeId}
      onSelect={() => {}}
      onRename={() => {}}
      onClose={() => {}}
      onOpen={() => {}}
    />
  )

  it('keeps a tab’s full name on the tab, where a truncated label cannot show it', () => {
    render(renderBar('a'))

    expect(screen.getByRole('tab', { name: /A name long enough/ })).toHaveAttribute(
      'title',
      'A name long enough to be truncated',
    )
  })

  it('scrolls the active tab into view when the active tab changes', () => {
    const { rerender } = render(renderBar('a'))
    const scroll = vi.mocked(Element.prototype.scrollIntoView)
    scroll.mockClear()

    rerender(renderBar('c'))

    expect(scroll).toHaveBeenCalledTimes(1)
    expect(scroll.mock.contexts[0]).toBe(screen.getByRole('tab', { name: /A name long enough/ }))
  })

  /**
   * ＋ follows the last tab, so on a crowded strip it sits against ⚙ at the window's right edge — where a menu
   * hanging rightwards from it opens off screen. It opens towards whichever side has the room.
   */
  it.each([
    ['left', 40, 'left-0'],
    ['right', 900, 'right-0'],
  ])('opens the new-tab menu towards the room on the %s', (_, left, anchor) => {
    render(renderBar('a'))
    const plus = screen.getByTestId('new-tab')
    vi.spyOn(plus, 'getBoundingClientRect').mockReturnValue({ left, right: left + 30 } as DOMRect)
    vi.spyOn(window, 'innerWidth', 'get').mockReturnValue(1024)

    fireEvent.click(plus)

    expect(screen.getByText('New Receiver').parentElement).toHaveClass(anchor)
  })
})
