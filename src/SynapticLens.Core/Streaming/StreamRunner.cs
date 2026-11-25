using SynapticLens.Core.Net;
using SynapticLens.Core.Timing;

namespace SynapticLens.Core.Streaming;

/// <summary>
/// In-process run unit: owns a <see cref="ScheduleExecutor"/> over an <see cref="IMessageChannel"/>
/// plus a <see cref="CancellationTokenSource"/> for stop. Used for lower-frequency streams.
/// </summary>
public sealed class StreamRunner : IStreamRunnable
{
    #region Non-Public Data Members

    private readonly ScheduleExecutor _executor;
    private readonly IMessageChannel _channel;
    private CancellationTokenSource? _cts;
    private Task? _runTask;

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public StreamRunner(string id, SendSchedule schedule, IMessageChannel channel, int loopCount)
    {
        Id = id;
        _channel = channel;
        _executor = new ScheduleExecutor(schedule, channel, loopCount);
        _executor.Sent += n => Sent?.Invoke(n);
        _executor.Looped += n => Looped?.Invoke(n);
        _executor.Completed += () => Completed?.Invoke();
        _executor.Errored += ex => Errored?.Invoke(ex);
    }

    public string Id { get; }
    public ExecutorState State
        => _executor.State;

    public event Action<SentNotification>? Sent;
    public event Action<int>? Looped;
    public event Action? Completed;
    public event Action<Exception>? Errored;

    public Task StartAsync(DateTimeOffset epoch, CancellationToken ct = default)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _runTask = Task.Run(() => _executor.RunAsync(epoch, _cts.Token), _cts.Token);
        return Task.CompletedTask;
    }

    public void Pause()
        => _executor.Pause();
    public void Resume()
        => _executor.Resume();

    public async Task StopAsync()
    {
        _cts?.Cancel();
        if (_runTask is not null)
        {
            try
            {
                await _runTask.ConfigureAwait(false);
            }
            catch
            {
                /* cancellation */
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        await _channel.DisposeAsync().ConfigureAwait(false);
        _cts?.Dispose();
    }

    #endregion
}
