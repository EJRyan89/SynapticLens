using System.Runtime.InteropServices;

namespace SynapticLens.Core.Timing;

/// <summary>
/// Holds the operating system's timer at millisecond resolution for as long as anything in the process needs
/// fine-grained waits, and gives it back when the last holder lets go.
/// </summary>
/// <remarks>
/// <b>Why it exists.</b> <see cref="ScheduleExecutor"/> sleeps most of the way to a send with <c>Task.Delay</c>
/// and spins the rest. On Windows the default timer ticks every 15.6 ms, so a delay asked for 12 ms ends anywhere
/// from 12 to about 28 ms later — past the send it was meant to stop short of, which is jitter no amount of spinning
/// afterwards can take back. At one-millisecond resolution the same delay overshoots by under two (measured
/// 2026-10-01: p50 3.5 ms → 0.4 ms, max 19 ms → 1.5 ms), and the spin covers the rest.
/// <para>
/// <b>Held only while a schedule runs.</b> A finer timer costs the whole machine some power, which is the reason
/// Windows does not run at it by default — so it is raised by the first running schedule and restored by the last,
/// not taken for the life of the process. Spinning for the whole margin instead was the alternative, and costs most
/// of a core per stream at 50 Hz.
/// </para>
/// <para>
/// Elsewhere the call is a no-op: Linux and macOS timers already resolve below a millisecond.
/// </para>
/// </remarks>
public sealed class TimerResolution
{
    #region Non-Public Data Members

    private readonly Action _raise;
    private readonly Action _restore;
    private readonly Lock _lock = new();
    private int _holders;

    #endregion

    #region Non-Public Properties/Methods

    [DllImport("winmm.dll")]
    private static extern uint timeBeginPeriod(uint uPeriod);

    [DllImport("winmm.dll")]
    private static extern uint timeEndPeriod(uint uPeriod);

    private void Release()
    {
        lock (_lock)
        {
            if (--_holders == 0)
            {
                _restore();
            }
        }
    }

    /// <summary>
    /// One holder's claim; disposing it twice releases once.
    /// </summary>
    private sealed class Lease(TimerResolution owner) : IDisposable
    {
        #region Non-Public Data Members

        private int _released;

        #endregion

        #region Non-Public Properties/Methods

        #endregion

        #region Public Interface

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                owner.Release();
            }
        }

        #endregion
    }

    #endregion

    #region Public Interface

    /// <param name="raise">Raises the resolution; called when the first holder arrives.</param>
    /// <param name="restore">Restores it; called when the last holder leaves.</param>
    public TimerResolution(Action raise, Action restore)
    {
        _raise = raise;
        _restore = restore;
    }

    /// <summary>
    /// The process's one instance: <c>timeBeginPeriod(1)</c> / <c>timeEndPeriod(1)</c> on Windows, nothing
    /// elsewhere.
    /// </summary>
    public static TimerResolution Shared { get; } = OperatingSystem.IsWindows()
        ? new(() => _ = timeBeginPeriod(1), () => _ = timeEndPeriod(1))
        : new(() => { }, () => { });

    /// <summary>
    /// How many holders the resolution currently has.
    /// </summary>
    public int Holders
    {
        get
        {
            lock (_lock)
            {
                return _holders;
            }
        }
    }

    /// <summary>
    /// Claims millisecond resolution until the returned lease is disposed.
    /// </summary>
    public IDisposable Acquire()
    {
        lock (_lock)
        {
            if (_holders++ == 0)
            {
                _raise();
            }
        }

        return new Lease(this);
    }

    #endregion
}
