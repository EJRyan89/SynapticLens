// A store written at most once per burst of changes, and a write that fails is reported rather than thrown.
//
// Kept free of any Electron dependency so it is unit-tested in plain Node, like startupFailure.cjs.
//
// **Why the report.** The renderer's save resolves as soon as main.cjs has the new value in memory; the write to
// disk happens here, later, from a timer. A write that fails there — a folder made read-only, a file held by a
// scanner — is therefore the one failure the renderer cannot see for itself, and an exception thrown from a timer
// in the main process is caught by nothing. `onError` is how it reaches the window.
//
// **Why the flush.** The same gap means a change still inside its window when the process exits is lost: the
// renderer was told it was saved. `flush` writes a pending change now, and main.cjs calls it from `before-quit`.

/**
 * @param {() => { store: unknown } | null} getStore The electron-store instance, or null before it exists.
 * @param {() => unknown} getObj The value to write.
 * @param {(error: Error) => void} onError Called when the write throws.
 * @param {number} [delay] How long a burst may go quiet before the write.
 * @returns {{ schedule: () => void, flush: () => void }} `schedule` starts or restarts the window; `flush`
 * writes at once if a write is pending, and does nothing otherwise.
 */
function debounceSave(getStore, getObj, onError, delay = 250) {
  /** @type {NodeJS.Timeout | null} */
  let timer = null

  // One write for both roads, so the timer and the flush cannot disagree about what a failure does.
  function write() {
    timer = null
    const s = getStore()
    if (!s) return
    try {
      s.store = getObj()
    } catch (error) {
      // electron-store throws an Error for each way a write fails: from `fs`, or from its own schema.
      onError(/** @type {Error} */ (error))
    }
  }

  return {
    schedule() {
      if (timer) clearTimeout(timer)
      timer = setTimeout(write, delay)
    },
    flush() {
      if (!timer) return
      clearTimeout(timer)
      write()
    },
  }
}

module.exports = { debounceSave }
