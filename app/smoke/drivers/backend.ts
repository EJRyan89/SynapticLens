import { execFileSync } from 'node:child_process'
import type { ElectronApplication } from '@playwright/test'

interface ProcessRow {
  readonly pid: number
  readonly parent: number
  readonly command: string
}

/**
 * Every process on the machine, with its parent and what it runs. The platform branch is the one way to ask the
 * operating system; macOS is not in the smoke matrix.
 */
function processTable(): ProcessRow[] {
  const listing =
    process.platform === 'win32'
      ? execFileSync(
          'powershell.exe',
          [
            '-NoProfile',
            '-Command',
            'Get-CimInstance Win32_Process | ForEach-Object { "$($_.ProcessId) $($_.ParentProcessId) $($_.Name)" }',
          ],
          { encoding: 'utf8' },
        )
      : execFileSync('ps', ['-eo', 'pid=,ppid=,args='], { encoding: 'utf8' })

  return listing
    .split(/\r?\n/)
    .map((line) => line.trim().match(/^(\d+)\s+(\d+)\s+(.*)$/))
    .filter((m): m is RegExpMatchArray => m !== null)
    .map(([, pid, parent, command]) => ({
      pid: Number(pid),
      parent: Number(parent),
      command: command!,
    }))
}

/**
 * The app's own API process: a descendant of the process Playwright launched, whose command names it.
 *
 * **A descendant, not a child.** On Windows the pid Playwright holds is a launcher, and the Electron main process
 * that spawns the API is its child — so the API sits a generation further down than "children of the app" suggests.
 *
 * **By ancestry rather than by name alone** because the suite runs two workers, each with its own app and its own
 * API: killing every `SynapticLens.Api` would take the other worker's flow down with this one.
 */
function backendPid(electronApp: ElectronApplication): number {
  const root = electronApp.process().pid
  if (!root) throw new Error('The launched app has no pid, so its API cannot be found.')

  const table = processTable()
  const descendants = new Set([root])
  // Parents can be listed after their children, so sweep until a pass adds nothing.
  for (let grew = true; grew;) {
    grew = false
    for (const row of table) {
      if (descendants.has(row.parent) && !descendants.has(row.pid)) {
        descendants.add(row.pid)
        grew = true
      }
    }
  }

  const apis = table.filter(
    (row) => descendants.has(row.pid) && row.command.includes('SynapticLens.Api'),
  )
  if (apis.length !== 1) {
    throw new Error(`Expected exactly one API process under pid ${root}, found ${apis.length}.`)
  }
  return apis[0]!.pid
}

/**
 * End the API out from under the app, the way a crash would — nothing the app asked for, so nothing it expected.
 */
export function killBackend(electronApp: ElectronApplication): void {
  process.kill(backendPid(electronApp))
}
