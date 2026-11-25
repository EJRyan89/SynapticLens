using SynapticLens.Core.Timing;

namespace SynapticLens.Core.Streaming;

/// <summary>
/// A startable/stoppable run unit. Implemented in-process by <see cref="StreamRunner"/> and
/// out-of-process by <see cref="WorkerHost"/>; both surface identical events so the host relays them
/// to SignalR uniformly regardless of execution path.
/// </summary>
public interface IStreamRunnable : IAsyncDisposable
{
    #region Public Interface

    /// <summary>
    /// Stable identifier for this run unit.
    /// </summary>
    string Id { get; }

    /// <summary>
    /// Current execution state.
    /// </summary>
    ExecutorState State { get; }

    /// <summary>
    /// Raised after each message is sent.
    /// </summary>
    event Action<SentNotification>? Sent;

    /// <summary>
    /// Raised at the end of each loop, carrying the completed loop number.
    /// </summary>
    event Action<int>? Looped;

    /// <summary>
    /// Raised once the run has completed all loops.
    /// </summary>
    event Action? Completed;

    /// <summary>
    /// Raised if the run terminates with an error.
    /// </summary>
    event Action<Exception>? Errored;

    /// <summary>
    /// Starts the run, aligning slot offsets to <paramref name="epoch"/>.
    /// </summary>
    Task StartAsync(DateTimeOffset epoch, CancellationToken ct = default);

    /// <summary>
    /// Pauses sending; slots already in flight are not interrupted.
    /// </summary>
    void Pause();

    /// <summary>
    /// Resumes a paused run.
    /// </summary>
    void Resume();

    /// <summary>
    /// Stops the run and releases its resources.
    /// </summary>
    Task StopAsync();

    #endregion
}
