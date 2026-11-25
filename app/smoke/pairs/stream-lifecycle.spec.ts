import { test, expect } from '../fixtures/app.js'
import { startMllpPeer } from '../fixtures/mllpPeer.js'
import { openWorkspace } from '../drivers/workspace.js'
import {
  createStream,
  pauseStream,
  resumeStream,
  startStream,
  stopStream,
  streamStatus,
} from '../drivers/simulator.js'
import { loadFixtureSource } from '../drivers/sourceLibrary.js'

/**
 * The stream's lifecycle controls, as the row reports them.
 *
 * Not a pair flow — nothing is being carried end to end here, so it asserts on state rather than on identity.
 * It belongs in the suite anyway: pause, resume and stop are the controls an operator reaches for most, and a
 * button that does nothing while the status keeps saying Running is exactly the class of defect a unit test
 * over the manager cannot see.
 *
 * Every assertion is on the **reported status**, never on elapsed time or on how many messages got out during a
 * pause. Those would be assertions about the machine's speed, which is what makes a suite like this flake.
 */
test('a stream reports pause, resume and stop, and a stopped stream stays stopped', async ({
  app,
}) => {
  const peer = await startMllpPeer()
  try {
    const pane = await openWorkspace(app.window, 'Simulator')
    await loadFixtureSource(pane)
    await createStream(pane, {
      name: 'smoke-lifecycle',
      role: 'Client',
      host: '127.0.0.1',
      port: peer.port,
      // Continuous — the form's own default, and the only shape these controls are about. A finite stream
      // reaches `Complete` by itself, and with two messages at 1 Hz it does so inside a second, while the
      // clicks below cost longer than that on a loaded machine. The assertions then stop being about the
      // controls at all: either the run completes between the resume and the stop, and the row reports
      // `Complete` where this expects `Stopped`, or it completes before the pause — where `Pause` and `Resume`
      // overwrite the status unconditionally and every assertion here passes without exercising anything.
      // Continuous removes both, because a schedule with no last loop has no `Complete` to reach.
      loops: 0,
    })

    await startStream(pane, 'smoke-lifecycle')

    await pauseStream(pane, 'smoke-lifecycle')
    await expect.poll(() => streamStatus(pane, 'smoke-lifecycle')).toBe('Paused')

    await resumeStream(pane, 'smoke-lifecycle')
    await expect.poll(() => streamStatus(pane, 'smoke-lifecycle')).toBe('Running')

    await stopStream(pane, 'smoke-lifecycle')
    await expect.poll(() => streamStatus(pane, 'smoke-lifecycle')).toBe('Stopped')

    // The assertion worth having: a stopped stream must *stay* stopped, rather than settle to Stopped and then
    // report something else a moment later.
    //
    // Its reach is narrower than it looks, and worth stating so nobody trusts it for more than it does. What
    // moves a stopped stream off Stopped is another *status* write — `Complete` arriving late from a runner
    // that was never really stopped is the one this catches. A runner left alive but silent would not be seen
    // here, because nothing about it writes the status. Against a *finite* stream this check was empty
    // altogether: the run had usually reached Complete before the stop, so it only asked whether a terminal
    // state stayed terminal. Continuous is what gives it something to be wrong about.
    await expect
      .poll(() => streamStatus(pane, 'smoke-lifecycle'), { timeout: 5_000, intervals: [500] })
      .toBe('Stopped')
  } finally {
    await peer.close()
  }
})
