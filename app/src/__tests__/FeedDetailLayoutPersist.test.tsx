import { render, screen } from '@testing-library/react'
import { describe, it, expect, vi } from 'vitest'

// Mock the panels library to isolate FeedDetailLayout's own gating: Group records whether it received a
// defaultLayout, and useDefaultLayout always offers one. jsdom can't run the real resize math (element
// geometry is stubbed), so this is how the "off must not override the default sizes" fix is pinned in a unit
// test; the actual pixels are verified in the running app.
vi.mock('react-resizable-panels', () => ({
  useDefaultLayout: () => ({ defaultLayout: { feed: 70, detail: 30 }, onLayoutChanged: () => {} }),
  Group: (props: { defaultLayout?: unknown; children?: React.ReactNode }) => (
    <div data-testid="group" data-has-layout={props.defaultLayout ? 'yes' : 'no'}>
      {props.children}
    </div>
  ),
  Panel: (props: { children?: React.ReactNode }) => <div>{props.children}</div>,
  Separator: () => <div role="separator" />,
}))

import FeedDetailLayout from '../shared/FeedDetailLayout.jsx'

describe('FeedDetailLayout persistence gating', () => {
  it('passes the remembered layout to the group when persist is on', () => {
    render(<FeedDetailLayout persist feed={<div>f</div>} detail={<div>d</div>} />)
    expect(screen.getByTestId('group')).toHaveAttribute('data-has-layout', 'yes')
  })

  it('withholds any layout when persist is off, so the panels keep their own default sizes', () => {
    // The fix: useDefaultLayout still offers a computed layout, but off must not apply it — otherwise the
    // default split silently changes from the panels' 60/40 to the library's even split.
    render(<FeedDetailLayout feed={<div>f</div>} detail={<div>d</div>} />)
    expect(screen.getByTestId('group')).toHaveAttribute('data-has-layout', 'no')
  })
})
