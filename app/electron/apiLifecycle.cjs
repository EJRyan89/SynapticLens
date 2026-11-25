// The API process from spawn to exit, as one state the window can be told about.
//
// Kept free of any *static* Electron or child_process dependency, like startupFailure.cjs: main.cjs passes in
// `spawn`, so this is unit-tested in plain Node with a fake child.
//
// **Why a state and not a log line.** The window opens whether or not the API started, and an API that dies later
// takes every action and every live feed with it. Logged, both look to the user like a UI that stopped answering.
// As a state, the renderer can say which happened and offer the one thing that helps: restarting the app.
//
// The states, each serialisable because it crosses IPC:
//   { status: 'starting' }
//   { status: 'running', port }
//   { status: 'failed', cause: 'timeout' }                    — no port within `timeoutMs`
//   { status: 'failed', cause: 'spawn', detail }              — the process could not be started at all
//   { status: 'failed', cause: 'exit', code, signal }         — it exited before announcing its port
//   { status: 'exited', code, signal }                        — it exited after, and nobody asked it to
// The token is never in a state: it reaches the renderer only through its own channel.
//
// The renderer's `ApiState` is the type of those states, so the two halves are checked against one declaration.

/** @typedef {import('../src/workspace/apiState.js').ApiState} ApiState */

/**
 * A failed state without its `status`: what `fail` is told.
 *
 * @typedef {ApiState extends infer S ? (S extends { status: 'failed' } ? Omit<S, 'status'> : never) : never} Failure
 */

/**
 * The members of a spawned child the lifecycle reads — structural, so a test can pass a fake.
 *
 * @typedef {{
 *   stdout: { on(event: 'data', listener: (data: Buffer | string) => void): unknown },
 *   stderr: { on(event: 'data', listener: (data: Buffer | string) => void): unknown },
 *   on(event: 'error', listener: (error: Error) => void): unknown,
 *   on(event: 'exit', listener: (code: number | null, signal: string | null) => void): unknown,
 *   killed: boolean,
 *   kill(): unknown,
 * }} ApiChild
 */

/**
 * @param {object} deps
 * @param {(command: string, args: string[], options: { windowsHide: boolean, env: NodeJS.ProcessEnv }) => ApiChild} deps.spawn
 *   child_process.spawn, or a fake.
 * @param {(state: ApiState) => void} deps.onState Called on every transition.
 * @param {{ log(...args: unknown[]): void, error(...args: unknown[]): void } | ((...args: unknown[]) => void)} [deps.log]
 *   Where the API's stderr and exit go.
 * @param {number} [deps.timeoutMs] How long to wait for the port.
 */
function createApiLifecycle({ spawn, onState, log = console, timeoutMs = 30000 }) {
  const write =
    typeof log === 'function' ? log : (/** @type {unknown[]} */ ...args) => log.log(...args)
  const writeError =
    typeof log === 'function' ? log : (/** @type {unknown[]} */ ...args) => log.error(...args)

  /** @type {ApiState} */
  let state = { status: 'starting' }
  /** @type {ApiChild | null} */
  let child = null
  let stopping = false

  /** @param {ApiState} next */
  const enter = (next) => {
    state = next
    onState(next)
  }

  /**
   * Spawn the API and resolve with its port and token once it announces both.
   *
   * @param {string} command
   * @param {string[]} args
   * @param {NodeJS.ProcessEnv} env
   * @returns {Promise<{ port: number, token: string | null }>}
   */
  function start(command, args, env) {
    enter({ status: 'starting' })
    return new Promise((resolve, reject) => {
      child = spawn(command, args, { windowsHide: true, env })
      let settled = false
      /** @type {string | null} */
      let token = null

      /**
       * @param {Failure} failure
       * @param {Error} error
       */
      const fail = (failure, error) => {
        if (settled) return
        settled = true
        clearTimeout(timer)
        enter({ status: 'failed', ...failure })
        reject(error)
      }

      const timer = setTimeout(
        () => fail({ cause: 'timeout' }, new Error('API did not report a port in time')),
        timeoutMs,
      )

      // Accumulated rather than matched per chunk. A `data` event is a slice of the pipe, not a line, so a
      // handshake line split across two chunks matches nothing. Kept only until the port arrives, so it cannot grow
      // with the process's ordinary logging.
      let handshake = ''
      child.stdout.on('data', (data) => {
        if (settled) return
        handshake += data.toString()

        // The token is printed first and the port last, so by the time the port matches the token is already in
        // the buffer. That ordering is the API's contract with this function — see the note in Program.cs.
        const tokenMatch = handshake.match(/SYNAPTICLENS_TOKEN\s+(\S+)/)
        if (tokenMatch) token = tokenMatch[1]

        const portMatch = handshake.match(/SYNAPTICLENS_LISTENING\s+(\d+)/)
        if (portMatch) {
          const port = parseInt(portMatch[1], 10)
          settled = true
          handshake = ''
          clearTimeout(timer)
          enter({ status: 'running', port })
          resolve({ port, token })
        }
      })
      child.stderr.on('data', (d) => writeError('[api]', d.toString()))

      child.on('error', (err) => fail({ cause: 'spawn', detail: err.message }, err))

      child.on('exit', (code, signal) => {
        write('[api] exited', code, signal)
        if (!settled) {
          fail(
            { cause: 'exit', code, signal },
            new Error(`API exited before reporting a port (${code ?? signal})`),
          )
          return
        }
        if (!stopping) enter({ status: 'exited', code, signal })
      })
    })
  }

  /** Stop the API on purpose, so its exit is not reported as a failure. */
  function stop() {
    stopping = true
    if (child && !child.killed) child.kill()
  }

  return {
    start,
    stop,
    get state() {
      return state
    },
  }
}

module.exports = { createApiLifecycle }
