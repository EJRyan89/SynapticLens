import { render, screen } from '@testing-library/react'
import { describe, it, expect, beforeEach, vi } from 'vitest'
import FeedDetailLayout from '../shared/FeedDetailLayout.jsx'
import { SPLIT_STORAGE_PREFIX } from '../shared/feedSplitStorage.js'

// The library persists split ratios through window.localStorage (default backing). Clear between tests so a
// seeded ratio can't leak forward.
beforeEach(() => localStorage.clear())

describe('FeedDetailLayout', () => {
  it('shows only the feed (no resize handle) when no detail is open', () => {
    render(<FeedDetailLayout feed={<div>the feed</div>} detail={null} />)

    expect(screen.getByText('the feed')).toBeInTheDocument()
    expect(screen.queryByRole('separator')).not.toBeInTheDocument()
  })

  it('splits feed and detail with a draggable handle when a detail is open', () => {
    render(<FeedDetailLayout feed={<div>the feed</div>} detail={<div>the detail</div>} />)

    expect(screen.getByText('the feed')).toBeInTheDocument()
    expect(screen.getByText('the detail')).toBeInTheDocument()
    // react-resizable-panels renders its handle as an ARIA separator.
    expect(screen.getByRole('separator')).toBeInTheDocument()
  })

  // jsdom stubs element geometry, so the library falls back to an even split and the *restored ratio* isn't
  // observable in the DOM — the drag→persist→restore round-trip is verified in the running app instead. What
  // IS observable here is the gate: whether the persisted split key is consulted at all.
  it('reads the persisted split key when persist is on', () => {
    const getItem = vi.spyOn(Storage.prototype, 'getItem')
    render(<FeedDetailLayout persist feed={<div>f</div>} detail={<div>d</div>} />)
    expect(getItem).toHaveBeenCalledWith(expect.stringContaining(SPLIT_STORAGE_PREFIX))
    getItem.mockRestore()
  })

  it('never touches the persisted split key when persist is off (the default experience)', () => {
    const getItem = vi.spyOn(Storage.prototype, 'getItem')
    render(<FeedDetailLayout feed={<div>f</div>} detail={<div>d</div>} />)
    expect(getItem).not.toHaveBeenCalledWith(expect.stringContaining(SPLIT_STORAGE_PREFIX))
    getItem.mockRestore()
  })
})
