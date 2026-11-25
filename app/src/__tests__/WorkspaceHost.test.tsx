import { render, screen } from '@testing-library/react'
import { describe, it, expect, vi } from 'vitest'

// Stub the workspace components so we test WorkspaceHost's own composition logic (type -> component,
// keep every tab mounted, show only the active one) without pulling in their Api/SignalR internals.
vi.mock('../simulator/SimulatorWorkspace.jsx', () => ({
  default: () => <div data-testid="view-Simulator">simulator</div>,
}))
vi.mock('../receiver/ReceiverWorkspace.jsx', () => ({
  default: () => <div data-testid="view-Receiver">receiver</div>,
}))
vi.mock('../generator/GeneratorWorkspace.jsx', () => ({
  default: () => <div data-testid="view-Generator">generator</div>,
}))
vi.mock('../validator/ValidatorWorkspace.jsx', () => ({
  default: () => <div data-testid="view-Validator">validator</div>,
}))

import WorkspaceHost from '../workspace/WorkspaceHost.jsx'
import type { WorkspaceTab } from '../workspace/workspaceContext.js'
import { WORKSPACE_TYPES } from '../workspace/workspaceTypes.js'
import commonEn from '../i18n/locales/en/common.json'

const tabs: WorkspaceTab[] = [
  { workspaceId: 'a', type: 'Simulator', displayName: 'Sim 1' },
  { workspaceId: 'b', type: 'Receiver', displayName: 'Recv 1' },
]

// Closing from a crash fallback is errorBoundaries.test.tsx's subject; nothing here crashes.
const noop = () => {}

describe('WorkspaceHost', () => {
  it('renders the matching component for each tab type', () => {
    render(<WorkspaceHost tabs={tabs} activeId="a" onClose={noop} />)
    expect(screen.getByTestId('view-Simulator')).toBeInTheDocument()
    expect(screen.getByTestId('view-Receiver')).toBeInTheDocument()
  })

  it('keeps every tab mounted but shows only the active one', () => {
    render(<WorkspaceHost tabs={tabs} activeId="b" onClose={noop} />) // Receiver active

    expect(screen.getByTestId('view-Simulator').closest('div[style]')).toHaveStyle({
      display: 'none',
    })
    expect(screen.getByTestId('view-Receiver').closest('div[style]')).toHaveStyle({
      display: 'block',
    })
  })

  it('renders no workspace views when there are no tabs', () => {
    const { container } = render(<WorkspaceHost tabs={[]} activeId={null} onClose={noop} />)
    expect(container.querySelector('[data-testid^="view-"]')).toBeNull()
  })

  it('skips a tab whose type this build no longer ships, without crashing', () => {
    // e.g. an Analyzer tab restored from a session saved by an older version.
    const stale: WorkspaceTab[] = [
      ...tabs,
      { workspaceId: 'c', type: 'Analyzer', displayName: 'Anz 1' },
    ]
    render(<WorkspaceHost tabs={stale} activeId="a" onClose={noop} />)

    expect(screen.getByTestId('view-Simulator')).toBeInTheDocument()
    expect(screen.queryByTestId('view-Analyzer')).not.toBeInTheDocument()
  })
})

describe('every registered workspace type is registered everywhere', () => {
  // A workspace type is declared in three frontend places and one backend one, and only two of the four
  // failures are visible. `WorkspaceTypeName` is typed from the generated contract, so `npm run typecheck`
  // catches a type the C# enum lacks. These cover the other two, which are silent:
  //
  //   keys(COMPONENTS) == WORKSPACE_TYPES ⊆ WorkspaceType
  //
  // with `Analyzer` the enum member deliberately in neither. The tests above drive a literal two-tab fixture
  // — which is why Generator and Validator went uncovered here until this block existed.

  it.each(WORKSPACE_TYPES.map((wt) => wt.type))(
    '%s has a component, so its tab renders something',
    (type) => {
      // `WorkspaceHost` returns null for a type it has no component for, deliberately, so that a session
      // restored from an older build does not crash on a retired tab. That same branch silently swallows a
      // genuine registration mistake: the tab opens, the panel is empty, and nothing reports it.
      render(
        <WorkspaceHost
          tabs={[{ workspaceId: 'w', type, displayName: type }]}
          activeId="w"
          onClose={noop}
        />,
      )

      expect(screen.getByTestId(`view-${type}`)).toBeInTheDocument()
    },
  )

  it.each(WORKSPACE_TYPES.map((wt) => wt.type))(
    '%s has its name and description in prose',
    (type) => {
      // A missing entry renders the raw key on screen, and `i18n:check` cannot see it: these keys are dynamic
      // (`t(`types.${type}.name`)`) and reach the scanner only through the hand-written `i18n-keys:`
      // annotations in TabBar.tsx and Landing.tsx, which a newly added type would not appear in.
      const types = commonEn.types as Record<string, { name?: string; description?: string }>

      expect(types[type]?.name, `common.types.${type}.name is missing`).toBeTruthy()
      expect(types[type]?.description, `common.types.${type}.description is missing`).toBeTruthy()
    },
  )
})
