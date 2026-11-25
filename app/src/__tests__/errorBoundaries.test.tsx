import { render, screen, fireEvent } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import '../i18n/index.js'

// React unmounts everything above an uncaught render error, so without a boundary one workspace that throws while
// rendering blanks the whole window and takes every other tab's state with it. Each tab is its own boundary, and
// the app has one more around everything else.

const boom = { simulator: false }
vi.mock('../simulator/SimulatorWorkspace.jsx', () => ({
  default: () => {
    if (boom.simulator) throw new Error('cannot read properties of undefined')
    return <p>simulator content</p>
  },
}))
vi.mock('../receiver/ReceiverWorkspace.jsx', () => ({ default: () => <p>receiver content</p> }))
vi.mock('../generator/GeneratorWorkspace.jsx', () => ({ default: () => null }))
vi.mock('../validator/ValidatorWorkspace.jsx', () => ({ default: () => null }))

import WorkspaceHost from '../workspace/WorkspaceHost.jsx'
import { AppCrash } from '../workspace/CrashFallback.jsx'
import type { WorkspaceTab } from '../workspace/workspaceContext.js'

const tabs: WorkspaceTab[] = [
  { workspaceId: 'sim', type: 'Simulator', displayName: 'Simulator 1' },
  { workspaceId: 'recv', type: 'Receiver', displayName: 'Receiver 1' },
] as WorkspaceTab[]

beforeEach(() => {
  boom.simulator = false
  // React logs every caught render error; the noise is expected here and would bury a real failure.
  vi.spyOn(console, 'error').mockImplementation(() => {})
})
afterEach(() => {
  vi.restoreAllMocks()
  delete window.synapticLens
})

describe('a workspace that throws while rendering', () => {
  it('shows its own fallback, with the error, while the other tabs keep working', () => {
    boom.simulator = true
    render(<WorkspaceHost tabs={tabs} activeId="sim" onClose={() => {}} />)

    const alert = screen.getByRole('alert')
    expect(alert).toHaveTextContent('This workspace stopped working')
    expect(alert).toHaveTextContent('cannot read properties of undefined')
    // The sibling tab is mounted (hidden, as every inactive tab is) and untouched.
    expect(screen.getByText('receiver content')).toBeInTheDocument()
  })

  it('reloads the workspace afresh', () => {
    boom.simulator = true
    render(<WorkspaceHost tabs={tabs} activeId="sim" onClose={() => {}} />)

    boom.simulator = false
    fireEvent.click(screen.getByRole('button', { name: 'Reload workspace' }))

    expect(screen.getByText('simulator content')).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('offers to close the tab instead', () => {
    boom.simulator = true
    const onClose = vi.fn()
    render(<WorkspaceHost tabs={tabs} activeId="sim" onClose={onClose} />)

    fireEvent.click(screen.getByRole('button', { name: 'Close tab' }))

    expect(onClose).toHaveBeenCalledWith('sim')
  })
})

describe('the app-wide fallback', () => {
  it('names the error and restarts the app through the bridge', () => {
    const relaunch = vi.fn(() => Promise.resolve())
    window.synapticLens = { relaunch } as unknown as Window['synapticLens']
    render(<AppCrash error={new Error('state went sideways')} />)

    expect(screen.getByRole('alert')).toHaveTextContent('state went sideways')
    fireEvent.click(screen.getByRole('button', { name: 'Restart SynapticLens' }))

    expect(relaunch).toHaveBeenCalled()
  })
})
