// Chooses the port the Vite dev server binds and the Electron renderer then connects to. Pure apart from
// `freePort`, which has to ask the OS; the precedence logic is where the edge cases are, so it is separated and
// tested. See app/scripts/dev.mjs for the caller.
//
// The default is an OS-assigned port rather than a fixed one, because a fixed port is a machine-global resource
// and this repo runs several worktrees at once (.claude/skills/orchestrate/SKILL.md). Removing the collision
// beats coordinating it — the same move the smoke suite's per-run certificate made.

import net from 'node:net'

const FLAG = '--port'

/** Set this to pin the port from an environment that cannot pass an argument (a launch task, a shell profile). */
const ENV_VAR = 'SYNAPTICLENS_DEV_PORT'

/**
 * Reject a bad port loudly rather than falling back to the default.
 *
 * Someone who asked for a specific port wants that port; silently substituting another is how a dev server ends
 * up somewhere its debugger, proxy or bookmark is not looking.
 */
function parsePort(value, source) {
  const port = Number(value)
  if (!Number.isInteger(port) || port < 1 || port > 65535) {
    throw new Error(`${source} is not a valid port: ${JSON.stringify(value)}`)
  }

  return port
}

/**
 * The port the caller explicitly asked for, or `null` when they did not care.
 *
 * An argument beats the environment, because the argument is the more specific and more deliberate of the two —
 * a shell that exports the variable should not override the flag typed on this particular run.
 */
export function requestedPort({ argv = [], env = {} } = {}) {
  const index = argv.indexOf(FLAG)
  if (index !== -1) {
    return { port: parsePort(argv[index + 1], FLAG), source: 'argument' }
  }

  const inline = argv.find((arg) => arg.startsWith(`${FLAG}=`))
  if (inline !== undefined) {
    return { port: parsePort(inline.slice(FLAG.length + 1), FLAG), source: 'argument' }
  }

  const fromEnv = env[ENV_VAR]
  if (fromEnv !== undefined && fromEnv !== '') {
    return { port: parsePort(fromEnv, ENV_VAR), source: 'environment' }
  }

  return null
}

/**
 * A port the OS says is free, by binding port 0 and reading back what it assigned.
 *
 * There is a window between closing this socket and Vite binding the same number, and nothing closes it. It is
 * left deliberately: the caller passes `--strictPort`, so losing that race is a loud startup failure rather than
 * a dev server quietly landing on a neighbouring port — which is the outcome that actually costs an hour,
 * because Electron would then be pointed at another worktree's renderer and everything would look fine.
 */
export function freePort(host) {
  return new Promise((resolve, reject) => {
    const server = net.createServer()
    server.once('error', reject)
    server.listen({ host, port: 0 }, () => {
      const address = server.address()
      if (address === null || typeof address === 'string') {
        server.close(() => reject(new Error('Could not read an assigned port from the OS')))
        return
      }

      server.close(() => resolve(address.port))
    })
  })
}

/** The port to use and where it came from — the `source` is reported to the user, so it is part of the answer. */
export async function resolveDevPort({ argv = [], env = {}, host } = {}) {
  return requestedPort({ argv, env }) ?? { port: await freePort(host), source: 'assigned' }
}
