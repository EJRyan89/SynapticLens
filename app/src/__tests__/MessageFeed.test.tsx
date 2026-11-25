import { render, screen, fireEvent } from '@testing-library/react'
import { describe, it, expect, vi } from 'vitest'
import MessageFeed from '../shared/MessageFeed.jsx'

const columns = [
  { key: 'type', label: 'Type' },
  { key: 'bytes', label: 'Bytes' },
]

describe('MessageFeed (shared sent/received feed)', () => {
  it('renders rows and fires row click', () => {
    const rows = [
      { _key: 'a', type: 'ADT^A01', bytes: 100 },
      { _key: 'b', type: 'ORU^R01', bytes: 200 },
    ]
    const onRowClick = vi.fn()
    render(<MessageFeed label="Feed" rows={rows} columns={columns} onRowClick={onRowClick} />)

    expect(screen.getByText('ADT^A01')).toBeInTheDocument()
    expect(screen.getByText('2 messages')).toBeInTheDocument()
    fireEvent.click(screen.getByText('ORU^R01'))
    expect(onRowClick).toHaveBeenCalledWith(rows[1])
  })

  it('marks the selected row via aria-selected', () => {
    const rows = [
      { _key: 'a', type: 'ADT^A01', bytes: 100 },
      { _key: 'b', type: 'ORU^R01', bytes: 200 },
    ]
    render(<MessageFeed label="Feed" rows={rows} columns={columns} selectedKey="b" />)

    expect(screen.getByText('ADT^A01').closest('tr')).toHaveAttribute('aria-selected', 'false')
    expect(screen.getByText('ORU^R01').closest('tr')).toHaveAttribute('aria-selected', 'true')
  })

  it('gives the selected row its own surface and an accent bar, without shifting the others', () => {
    const rows = [
      { _key: 'a', type: 'ADT^A01', bytes: 100 },
      { _key: 'b', type: 'ORU^R01', bytes: 200 },
    ]
    render(<MessageFeed label="Feed" rows={rows} columns={columns} selectedKey="b" />)
    const row = (text: string) => screen.getByText(text).closest('tr')

    // The surface is held to AA by themeContrast.test.ts. What it cannot carry is the distinction from hover:
    // at AA no colour reaches even 1.3:1 against --surface-2, so the bar is what actually says "this one".
    expect(row('ORU^R01')).toHaveClass('bg-surface-selected', 'border-accent')
    // Selected and hover have been the same surface twice — docs/guidelines/code-review.md.
    expect(row('ORU^R01')).not.toHaveClass('hover:bg-surface2')
    expect(row('ADT^A01')).not.toHaveClass('bg-surface-selected')

    // Every row reserves the bar's width, so moving the selection does not shift the columns beside it.
    // Whether the border *paints* is a browser question: jsdom has no layout and reports every rect as zero.
    expect(row('ORU^R01')).toHaveClass('border-l-2')
    expect(row('ADT^A01')).toHaveClass('border-l-2', 'border-transparent')
  })

  it('caps the visible rows at the ring-buffer limit', () => {
    const rows = Array.from({ length: 50 }, (_, i) => ({ _key: i, type: `T${i}`, bytes: i }))
    render(<MessageFeed label="Feed" rows={rows} columns={columns} cap={10} />)
    // Header still reports the true total...
    expect(screen.getByText('50 messages')).toBeInTheDocument()
    // ...but only the last 10 rows are rendered.
    expect(screen.queryByText('T0')).not.toBeInTheDocument()
    expect(screen.getByText('T49')).toBeInTheDocument()
  })

  it('reports `total` instead of the row count when the caller passes one', () => {
    // The aggregate feed merges a *bounded* slice of each bucket, so rows.length is no longer the true
    // number of messages seen. Without this override the header would silently under-report.
    const rows = [{ _key: 'a', type: 'ADT^A01', bytes: 1 }]
    render(<MessageFeed label="Feed" rows={rows} columns={columns} total={4321} />)

    expect(screen.getByText('4321 messages')).toBeInTheDocument()
    expect(screen.queryByText('1 message')).not.toBeInTheDocument()
  })

  it('reports matched-of-total while a filter is active', () => {
    // The rows arrive already filtered — narrowing happens upstream, before the aggregate merge — so the feed
    // only has to say that what it is showing is a subset.
    const rows = [{ _key: 'a', type: 'ADT^A01', bytes: 1 }]
    render(<MessageFeed label="Feed" rows={rows} columns={columns} total={40} filtered />)

    expect(screen.getByText('1 of 40 messages')).toBeInTheDocument()
    expect(screen.queryByText('40 messages')).not.toBeInTheDocument()
  })

  it('still reports the plain total when no filter is active', () => {
    // Guards the decision not to derive "filtered" from `rows.length !== total`: the aggregate view already
    // renders a bounded slice of a larger total, and that case must keep reporting the true total.
    const rows = [{ _key: 'a', type: 'ADT^A01', bytes: 1 }]
    render(<MessageFeed label="Feed" rows={rows} columns={columns} total={40} />)

    expect(screen.getByText('40 messages')).toBeInTheDocument()
    expect(screen.queryByText('1 of 40 messages')).not.toBeInTheDocument()
  })

  it('says so when a filter matches nothing, rather than showing a bare empty table', () => {
    render(<MessageFeed label="Feed" rows={[]} columns={columns} total={40} filtered />)

    expect(screen.getByText('No messages match the filter')).toBeInTheDocument()
  })

  it('shows no such message for an empty feed that is simply empty', () => {
    // A stream that has not sent anything yet is not a failed search, and must not grow a line saying it is.
    render(<MessageFeed label="Feed" rows={[]} columns={columns} />)

    expect(screen.queryByText('No messages match the filter')).not.toBeInTheDocument()
  })

  it('renders a caller-supplied control in the header row', () => {
    render(
      <MessageFeed
        label="Feed"
        rows={[]}
        columns={columns}
        headerExtra={<button type="button">All streams</button>}
      />,
    )

    expect(screen.getByRole('button', { name: 'All streams' })).toBeInTheDocument()
  })

  // The feed is the one way into a message, so it has to work without a mouse: a single Tab stop, arrows to
  // move, Enter or Space to open. Moving does not open — opening fetches the message, and an arrow held down
  // would fetch every row it passed.
  describe('by keyboard', () => {
    const rows = [
      { _key: 'a', type: 'ADT^A01', bytes: 100 },
      { _key: 'b', type: 'ORU^R01', bytes: 200 },
      { _key: 'c', type: 'ACK', bytes: 50 },
    ]
    const rowOf = (text: string) => screen.getByText(text).closest('tr') as HTMLElement

    it('is a named grid with exactly one row in the tab order', () => {
      render(
        <MessageFeed rows={rows} columns={columns} onRowClick={() => {}} label="Sent messages" />,
      )

      expect(screen.getByRole('grid', { name: 'Sent messages' })).toBeInTheDocument()
      const tabbable = screen.getAllByRole('row').filter((r) => r.getAttribute('tabindex') === '0')
      expect(tabbable).toHaveLength(1)
    })

    it('puts the tab stop on the open row when there is one', () => {
      render(
        <MessageFeed
          rows={rows}
          columns={columns}
          onRowClick={() => {}}
          selectedKey="b"
          label="Feed"
        />,
      )

      expect(rowOf('ORU^R01')).toHaveAttribute('tabindex', '0')
      expect(rowOf('ADT^A01')).toHaveAttribute('tabindex', '-1')
    })

    it('moves with the arrows, Home and End, without opening anything', () => {
      const onRowClick = vi.fn()
      render(<MessageFeed rows={rows} columns={columns} onRowClick={onRowClick} label="Feed" />)
      rowOf('ADT^A01').focus()

      fireEvent.keyDown(document.activeElement!, { key: 'ArrowDown' })
      expect(document.activeElement).toBe(rowOf('ORU^R01'))
      fireEvent.keyDown(document.activeElement!, { key: 'End' })
      expect(document.activeElement).toBe(rowOf('ACK'))
      fireEvent.keyDown(document.activeElement!, { key: 'ArrowDown' }) // already last: stays
      expect(document.activeElement).toBe(rowOf('ACK'))
      fireEvent.keyDown(document.activeElement!, { key: 'Home' })
      expect(document.activeElement).toBe(rowOf('ADT^A01'))
      fireEvent.keyDown(document.activeElement!, { key: 'ArrowUp' }) // already first: stays
      expect(document.activeElement).toBe(rowOf('ADT^A01'))

      expect(onRowClick).not.toHaveBeenCalled()
    })

    it('opens the focused row with Enter or Space', () => {
      const onRowClick = vi.fn()
      render(<MessageFeed rows={rows} columns={columns} onRowClick={onRowClick} label="Feed" />)
      rowOf('ORU^R01').focus()

      fireEvent.keyDown(document.activeElement!, { key: 'Enter' })
      fireEvent.keyDown(document.activeElement!, { key: ' ' })

      expect(onRowClick).toHaveBeenCalledTimes(2)
      expect(onRowClick).toHaveBeenCalledWith(rows[1])
    })

    it('keeps the tab stop on the same message as new rows arrive', () => {
      const { rerender } = render(
        <MessageFeed rows={rows} columns={columns} onRowClick={() => {}} label="Feed" />,
      )
      rowOf('ADT^A01').focus()
      fireEvent.keyDown(document.activeElement!, { key: 'ArrowDown' })

      rerender(
        <MessageFeed
          rows={[...rows, { _key: 'd', type: 'ORM^O01', bytes: 10 }]}
          columns={columns}
          onRowClick={() => {}}
          label="Feed"
        />,
      )

      expect(rowOf('ORU^R01')).toHaveAttribute('tabindex', '0')
    })
  })
})
