// Full dev-mode launcher: builds the backend if needed, starts the Vite dev server, waits for it,
// then launches Electron pointed at it. Run via `npm start` (from the repo root or app/).
import { spawn, spawnSync } from 'node:child_process'
import { existsSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import net from 'node:net'
import treeKill from 'tree-kill'

import { resolveDevPort } from './lib/dev-port.mjs'

const here = dirname(fileURLToPath(import.meta.url)) // app/scripts
const appDir = resolve(here, '..') // app
const repoRoot = resolve(appDir, '..') // repo root
// Pin the dev host to IPv4. Vite 8 binds `localhost` to IPv6 (::1) on Windows, but the readiness probe and the
// Electron renderer URL below use this address — keeping all three on 127.0.0.1 avoids a v4/v6 mismatch that
// otherwise makes the probe hang ("Vite did not start on …") even though Vite is up.
const HOST = '127.0.0.1'
// No fixed port: the OS assigns one unless `--port N` or SYNAPTICLENS_DEV_PORT says otherwise. A pinned port is
// machine-global, and this repo runs several worktrees at once — the second one to start would fail outright.
// Nothing downstream needs to know the number: Electron takes its URL from ELECTRON_RENDERER_URL below, and the
// backend port is discovered separately from the API's own stdout.
const { port: PORT, source: PORT_SOURCE } = await resolveDevPort({
  argv: process.argv,
  env: process.env,
  host: HOST,
})
const INSPECT = process.argv.includes('--inspect') // launch Electron's main process with a debugger on :9229
const sh = { shell: true, stdio: 'inherit' }

const children = []
const run = (cmd, args, opts = {}) => {
  const p = spawn(cmd, args, { ...sh, ...opts })
  children.push(p)
  return p
}
// `treeKill`, not `p.kill()`. Every child here is spawned through a shell, so `p.kill()` terminates `cmd.exe`
// and leaves the real Vite and Electron processes running as its grandchildren — measured, with a shell-spawned
// sleeper outliving the kill. So the SIGINT/SIGTERM handling below looked correct and orphaned a dev server on
// every Ctrl+C. `tree-kill` walks the tree (`taskkill /T /F` on Windows), which is what actually reaches them.
// Async, and every caller must await it: `tree-kill` shells out to `taskkill`, so exiting straight after calling
// it kills this process before the kill it just asked for has happened — which orphans exactly the children the
// shutdown existed to collect. The callback also swallows the throw for a child that has already gone, which is
// the normal case for whichever one exited and triggered the shutdown.
const shutdown = () =>
  Promise.all(
    children.map((p) =>
      p.pid === undefined
        ? Promise.resolve()
        : new Promise((done) => treeKill(p.pid, 'SIGTERM', () => done())),
    ),
  )
// Clean up children on Ctrl+C (SIGINT) and on task/parent termination (SIGTERM) — the latter is what VS Code
// sends when it stops a background launch task, so handling it prevents orphaned Vite/Electron processes.
for (const sig of ['SIGINT', 'SIGTERM']) {
  process.on(sig, () => {
    void shutdown().then(() => process.exit(0))
  })
}

function waitForPort(port, host = HOST, timeoutMs = 60000) {
  const start = Date.now()
  return new Promise((res, rej) => {
    const attempt = () => {
      const sock = net.connect(port, host)
      sock.once('connect', () => {
        sock.destroy()
        res()
      })
      sock.once('error', () => {
        sock.destroy()
        if (Date.now() - start > timeoutMs) rej(new Error(`Vite did not start on :${port}`))
        else setTimeout(attempt, 300)
      })
    }
    attempt()
  })
}

// Say which commit is about to run. Cheap, and it answers "which build am I looking at?" without asking the
// app — the question that matters whenever a fix is on one branch and the window in front of you is from
// another. Silent when git is unavailable; knowing the branch is a convenience, not a precondition for booting.
function describeCheckout() {
  const git = (...args) => spawnSync('git', args, { cwd: repoRoot, encoding: 'utf8' })
  const branch = git('rev-parse', '--abbrev-ref', 'HEAD')
  if (branch.status !== 0) return null
  const sha = git('rev-parse', '--short', 'HEAD')
  const dirty = git('status', '--porcelain')
  const suffix = dirty.status === 0 && dirty.stdout.trim() ? ' +local changes' : ''
  return `${branch.stdout.trim()} @ ${sha.stdout.trim()}${suffix}`
}
const checkout = describeCheckout()
if (checkout) {
  console.log(`[dev] ${checkout}`)
}

// 1) Electron (dev) spawns the Debug API DLL — build the backend once if it isn't there yet.
const apiDll = join(
  repoRoot,
  'src',
  'SynapticLens.Api',
  'bin',
  'Debug',
  'net10.0',
  'SynapticLens.Api.dll',
)
if (!existsSync(apiDll)) {
  console.log('[dev] Building backend (first run)…')
  const build = spawnSync('dotnet', ['build', join(repoRoot, 'SynapticLens.slnx')], {
    ...sh,
    cwd: repoRoot,
  })
  if (build.status !== 0) {
    console.error('[dev] Backend build failed.')
    process.exit(build.status ?? 1)
  }
}

// 2) Vite dev server. `--strictPort` still, even though the port is now usually assigned rather than chosen:
// if something takes it in the gap between the OS assigning it and Vite binding it, failing is what we want.
// Vite's default behaviour is to step to the next free port, which would leave Electron below pointed at
// whatever is on the original one — on this machine, plausibly another worktree's app, looking perfectly fine.
console.log(`[dev] Starting Vite on :${PORT} (${PORT_SOURCE})…`)
run('npm', ['run', 'dev', '--', '--host', HOST, '--port', String(PORT), '--strictPort'], {
  cwd: appDir,
})

// 3) Once it's up, launch Electron pointed at it. Quit everything when Electron exits.
await waitForPort(PORT)
console.log(`[dev] Starting Electron…${INSPECT ? ' (main inspector on ws://127.0.0.1:9229)' : ''}`)
const electron = run('npm', ['run', INSPECT ? 'electron:inspect' : 'electron'], {
  cwd: appDir,
  env: { ...process.env, ELECTRON_RENDERER_URL: `http://${HOST}:${PORT}` },
})
electron.on('exit', (code) => {
  void shutdown().then(() => process.exit(code ?? 0))
})
