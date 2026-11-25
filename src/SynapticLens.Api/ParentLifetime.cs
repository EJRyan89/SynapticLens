namespace SynapticLens.Api;

/// <summary>
/// Stops the API when the process that spawned it goes away.
/// </summary>
/// <remarks>
/// The parent's end of the API's standard input is the channel, and the API reads it until it ends. This mirrors
/// the worker, which exits when its own stdin does. A parent that dies by any road — a crash, Task Manager, an
/// <c>app.exit</c> — has every handle it held closed by the operating system, its end of this pipe included, so one
/// read that returns zero covers all of them. Nothing has to be sent: the parent only has to leave its end open
/// for as long as it wants the API running.
/// <para>
/// There is no Job Object. Kill-on-close would have to be held by the Electron main process, which has no Job
/// Object API, so it would take a native module or a Windows-only handle duplicated into the parent for a case
/// the pipe already covers.
/// </para>
/// <para>
/// The read carries no cancellation token. The task is detached, and a stop for any other reason ends the process
/// with the read still blocked, as the worker's does.
/// </para>
/// </remarks>
public static class ParentLifetime
{
    #region Non-Public Data Members

    // Anything the parent writes is not a command and is discarded; only the end of the stream means anything.
    private const int DiscardBufferBytes = 256;

    private static readonly Action<ILogger, Exception?> LogParentGone = LoggerMessage.Define(
        LogLevel.Information,
        new EventId(1, nameof(LogParentGone)),
        "The parent's end of standard input closed; the API is stopping.");

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Reads <paramref name="input"/> to its end, then asks the host to stop.
    /// </summary>
    /// <param name="input">The API's standard input.</param>
    /// <param name="lifetime">The host to stop.</param>
    /// <param name="logger">Where the reason for stopping is written.</param>
    /// <returns>A task that completes once the host has been asked to stop.</returns>
    /// <remarks>
    /// An <see cref="IOException"/> is the same end as a zero-length read, because a pipe whose other side has gone
    /// surfaces as one on some platforms. An input that is already at its end stops the host at once.
    /// </remarks>
    public static async Task StopWhenInputEndsAsync(Stream input, IHostApplicationLifetime lifetime, ILogger logger)
    {
        byte[] discard = new byte[DiscardBufferBytes];
        try
        {
            while (await input.ReadAsync(discard) > 0)
            {
                // Discarded on purpose; see DiscardBufferBytes.
            }
        }
        catch (IOException)
        {
            // A broken pipe: the parent is gone, which is what the end of the stream means.
        }

        LogParentGone(logger, null);
        lifetime.StopApplication();
    }

    #endregion
}
