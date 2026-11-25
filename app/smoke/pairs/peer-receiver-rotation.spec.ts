import fs from 'node:fs'
import path from 'node:path'
import { test, expect } from '../fixtures/app.js'
import { messageWithId } from '../fixtures/messages.js'
import { dialAndSend } from '../fixtures/mllpPeer.js'
import { openWorkspace } from '../drivers/workspace.js'
import { startCapturingReceiver, boundPort } from '../drivers/receiver.js'

// Enough traffic to roll several 1 kB files: the fixture message is ~110 bytes, so ~9 fit per file.
const CONTROL_IDS = Array.from({ length: 40 }, (_, i) => `SMOKEROT${String(i).padStart(4, '0')}`)

/**
 * A capture that is bounded actually stays bounded, against the packaged app.
 *
 * The unit tests pin rotation over a mock file system, which is the right place for "does it roll at the cap"
 * and "which file is retired". This asks the one question they cannot: whether a real receiver, wired through
 * the real config surface, writes real files to a real disk and stops growing. A rotation that worked perfectly
 * in memory and never reached `FileSink` from the form would pass every one of them.
 *
 * Peer-as-producer via `dialAndSend`, because the capture is on the *receiving* side and driving it from the
 * app's own Simulator would put both ends of the exchange inside the thing under test.
 */
test('a receiver capturing with a file limit keeps the capture bounded', async ({ app }) => {
  const pane = await openWorkspace(app.window, 'Receiver')

  // Beside the seeded message library, inside the same throwaway LOCALAPPDATA the fixture already cleans up.
  // The folder deliberately does not exist: the sink creates it, which is what stops a typo'd path becoming a
  // receiver that starts happily and captures nothing.
  const captureDir = path.join(path.dirname(app.libraryDir), 'capture')
  const capturePath = path.join(captureDir, 'capture.hl7')

  await startCapturingReceiver(pane, { path: capturePath, maxFileKb: 1, maxFiles: 2 })
  const port = await boundPort(pane)

  const acked = await dialAndSend(port, CONTROL_IDS.map(messageWithId))

  // Everything arrived — rotation is not allowed to cost messages on the wire.
  expect(acked).toEqual(CONTROL_IDS)

  // And the capture is bounded. Polled because the last writes land just after the last ACK.
  await expect
    .poll(() => fs.readdirSync(captureDir).length, {
      message: 'the capture folder should hold exactly the two files it was capped at',
    })
    .toBe(2)

  // The *newest* messages are the ones kept — a circular buffer that retired the newest would hold two files
  // and be exactly backwards, which counting alone would wave through.
  const kept = fs
    .readdirSync(captureDir)
    .map((name) => fs.readFileSync(path.join(captureDir, name), 'utf8'))
    .join('')
  expect(kept).toContain(CONTROL_IDS[CONTROL_IDS.length - 1])
  expect(kept).not.toContain(CONTROL_IDS[0])
})
