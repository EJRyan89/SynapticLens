using System.Collections.Concurrent;
using SynapticLens.Core.Timing;

namespace SynapticLens.Core.Streaming;

/// <summary>
/// Registry of <see cref="IStreamRunnable"/>s with synchronized start. "Start All" captures one shared
/// epoch so every runner begins at the same wall-clock t=0; "Stop All" stops them together. Generic and
/// protocol-agnostic — callers decide in-process vs worker via <see cref="ShouldUseWorker"/>.
/// </summary>
public sealed class StreamCoordinator
{
    #region Non-Public Data Members

    private readonly ConcurrentDictionary<string, IStreamRunnable> _runners = new();

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Streams whose smallest interval is below this run out-of-process for timer isolation.
    /// </summary>
    public long WorkerThresholdMs { get; init; } = 200;

    /// <summary>
    /// Lead time added to the shared epoch so all runners are primed before t=0.
    /// </summary>
    public int StartLeadMs { get; init; } = 100;

    public void Add(IStreamRunnable runnable)
        => _runners[runnable.Id] = runnable;

    /// <summary>
    /// Deregisters a runner by id. Callers must do this when they retire a run unit, otherwise the registry
    /// grows forever and Start/Stop All keep reaching runners whose owner is long gone.
    /// </summary>
    public void Remove(string id)
        => _runners.TryRemove(id, out _);

    /// <summary>
    /// Worker dispatch decision for a given schedule.
    /// </summary>
    public bool ShouldUseWorker(SendSchedule schedule)
        => schedule.MinIntervalMs < WorkerThresholdMs;

    /// <summary>
    /// Start every registered runner against one shared epoch.
    /// </summary>
    public async Task StartAllAsync()
    {
        DateTimeOffset epoch = DateTimeOffset.UtcNow.AddMilliseconds(StartLeadMs);
        foreach (IStreamRunnable r in _runners.Values)
        {
            await r.StartAsync(epoch).ConfigureAwait(false);
        }
    }

    public async Task StopAllAsync()
    {
        foreach (IStreamRunnable r in _runners.Values)
        {
            await r.StopAsync().ConfigureAwait(false);
        }
    }

    #endregion
}
