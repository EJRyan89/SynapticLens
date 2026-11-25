// @vitest-environment node
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'
import { EventEmitter } from 'node:events'
import lifecycle from '../../electron/apiLifecycle.cjs'

const { createApiLifecycle } = lifecycle

/** A child process with the three things the lifecycle reads: stdout, stderr, and its own events. */
class FakeChild extends EventEmitter {
  readonly stdout = new EventEmitter()
  readonly stderr = new EventEmitter()
  killed = false
  kill = vi.fn(() => {
    this.killed = true
    return true
  })
  print(text: string) {
    this.stdout.emit('data', Buffer.from(text))
  }
}

let child: FakeChild
let states: unknown[]

function launch(timeoutMs = 30_000) {
  child = new FakeChild()
  states = []
  const api = createApiLifecycle({
    spawn: vi.fn(() => child),
    onState: (s: unknown) => states.push(s),
    log: () => {},
    timeoutMs,
  })
  const started = api.start('SynapticLens.Api', [], {})
  return { api, started }
}

beforeEach(() => {
  vi.useFakeTimers()
})
afterEach(() => {
  vi.useRealTimers()
})

describe('starting the API', () => {
  it('is starting until the port arrives, then running with the port and token', async () => {
    const { api, started } = launch()
    expect(api.state).toEqual({ status: 'starting' })

    child.print('SYNAPTICLENS_TOKEN abc123\n')
    child.print('SYNAPTICLENS_LISTEN')
    child.print('ING 5123\n')

    await expect(started).resolves.toEqual({ port: 5123, token: 'abc123' })
    expect(api.state).toEqual({ status: 'running', port: 5123 })
    expect(states).toEqual([{ status: 'starting' }, { status: 'running', port: 5123 }])
  })

  it('never puts the token in a state, which is what reaches the renderer', async () => {
    const { started } = launch()
    child.print('SYNAPTICLENS_TOKEN secret\nSYNAPTICLENS_LISTENING 5123\n')
    await started

    expect(JSON.stringify(states)).not.toContain('secret')
  })

  it('fails when no port is reported in time', async () => {
    const { api, started } = launch(1000)
    vi.advanceTimersByTime(1000)

    await expect(started).rejects.toThrow()
    expect(api.state).toEqual({ status: 'failed', cause: 'timeout' })
  })

  it('fails with the reason when the process cannot be spawned', async () => {
    const { api, started } = launch()
    child.emit('error', new Error('spawn SynapticLens.Api ENOENT'))

    await expect(started).rejects.toThrow('ENOENT')
    expect(api.state).toEqual({
      status: 'failed',
      cause: 'spawn',
      detail: 'spawn SynapticLens.Api ENOENT',
    })
  })

  it('fails with the exit code when the process exits before the handshake', async () => {
    const { api, started } = launch()
    child.emit('exit', 3, null)

    await expect(started).rejects.toThrow()
    expect(api.state).toEqual({ status: 'failed', cause: 'exit', code: 3, signal: null })
  })
})

describe('after it is running', () => {
  async function running() {
    const launched = launch()
    child.print('SYNAPTICLENS_TOKEN t\nSYNAPTICLENS_LISTENING 5123\n')
    await launched.started
    return launched.api
  }

  it('reports an exit nobody asked for, with its code and signal', async () => {
    const api = await running()
    child.emit('exit', null, 'SIGKILL')

    expect(api.state).toEqual({ status: 'exited', code: null, signal: 'SIGKILL' })
    expect(states.at(-1)).toEqual({ status: 'exited', code: null, signal: 'SIGKILL' })
  })

  it('reports nothing when the exit was its own stop', async () => {
    const api = await running()
    api.stop()
    child.emit('exit', 0, null)

    expect(child.kill).toHaveBeenCalled()
    expect(api.state).toEqual({ status: 'running', port: 5123 })
    expect(states).toHaveLength(2)
  })

  it('stops listening for the handshake, so later output cannot change the port', async () => {
    const api = await running()
    child.print('SYNAPTICLENS_LISTENING 9999\n')

    expect(api.state).toEqual({ status: 'running', port: 5123 })
  })
})
