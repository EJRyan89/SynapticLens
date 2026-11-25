using System.Diagnostics;

namespace SynapticLens.TestSupport;

/// <summary>
/// Polls until a condition holds, for state that settles a moment after the call that caused it returns.
/// </summary>
/// <remarks>
/// A receiver captures on its receive loop and a stream sends on its schedule, neither on the caller's thread,
/// so asserting the instant after the triggering call would be racing them.
/// <para>
/// The timeout is a **deadlock guard, not a timing claim** — it fails only if the state never arrives at all.
/// Nothing here asserts an upper bound on how long something took, which belongs to the machine rather than to
/// the code (see the wall-clock rule in the coding guidelines).
/// </para>
/// <para>
/// **So the default is deliberately far longer than any operation here takes.** A few seconds reads as generous
/// and is in fact a timing claim in disguise: the state these tests wait for arrives through a chain
/// of thread-pool continuations, and a CI runner sharing few cores between parallel test assemblies can starve
/// that chain for seconds. A longer guard costs nothing when the condition holds, because polling returns the
/// moment it does; it costs only the time a genuinely stuck test takes to report, which is time already lost.
/// <para>
/// **What a longer guard cannot fix is a state that has already gone.** A stream can be promoted to Running and
/// then to Complete between two consecutive handler invocations, so no poll interval reliably sees Running —
/// which is why <c>ServerRoleStreamTests.AConnectingPeerMovesTheStreamToRunning</c> latches the value inside the
/// event rather than polling for it. Read the distinction before reaching for this on a flaky test — polling
/// suits a state that <em>arrives and stays</em>, and a transition that passes through wants observing at its
/// edge.
/// </para>
/// </para>
/// </remarks>
public static class Wait
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Polls <paramref name="condition"/> until it holds, or throws once <paramref name="timeoutMs"/> elapses.
    /// </summary>
    public static async Task Until(Func<bool> condition, int timeoutMs = 30_000)
    {
        Stopwatch sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(25).ConfigureAwait(false);
        }
        throw new TimeoutException("Condition not met in time.");
    }

    #endregion
}
