using SynapticLens.Core.Net;
using SynapticLens.Core.Streaming;
using SynapticLens.Core.Tests.Common;
using SynapticLens.Core.Timing;

namespace SynapticLens.Core.Tests;

public class StreamCoordinatorTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    private static SendSchedule Schedule(long cycleMs, params long[] offsets)
    {
        List<SendSlot> slots = [.. offsets.Select((o, i) => new SendSlot(i, o, [(byte)i]))];
        return new SendSchedule(slots, cycleMs, 0, 0, 0, []);
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task StartAllRunsEveryRunnerOnSharedEpoch()
    {
        StreamCoordinator coord = new() { StartLeadMs = 20 };
        (IMessageChannel chA, List<byte[]> sendsA, _) = Substitutes.RecordingChannel();
        (IMessageChannel chB, List<byte[]> sendsB, _) = Substitutes.RecordingChannel();
        TaskCompletionSource doneA = new();
        TaskCompletionSource doneB = new();

        StreamRunner runnerA = new("A", Schedule(50, 0, 10), chA, loopCount: 1);
        StreamRunner runnerB = new("B", Schedule(50, 0, 10), chB, loopCount: 1);
        runnerA.Completed += () => doneA.TrySetResult();
        runnerB.Completed += () => doneB.TrySetResult();
        coord.Add(runnerA);
        coord.Add(runnerB);

        await coord.StartAllAsync();
        await Task.WhenAll(doneA.Task, doneB.Task).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, sendsA.Count);
        Assert.Equal(2, sendsB.Count);
    }

    [Fact]
    public void ShouldUseWorkerUsesThreshold()
    {
        StreamCoordinator coord = new() { WorkerThresholdMs = 200 };
        Assert.True(coord.ShouldUseWorker(Schedule(1000, 0, 50)));   // 50ms gap < 200
        Assert.False(coord.ShouldUseWorker(Schedule(1000, 0, 500))); // 500ms gap >= 200
    }

    /// <summary>
    /// Stopping the coordinator ends a continuous runner that was provably sending.
    /// </summary>
    /// <remarks>
    /// Latched on the first completed loop, so the stop lands on a run that has already sent both slots rather
    /// than on one a sleep merely hoped had started. A continuous schedule has no end of its own, so the only way
    /// its run settles as Stopped is the stop — and <see cref="StreamRunner.StopAsync"/> awaits that run, so once
    /// it returns nothing is left that could send. Counting sends across a second sleep would add nothing but a
    /// way to pass with nothing ever sent.
    /// </remarks>
    [Fact]
    public async Task StopAllStopsRunningRunners()
    {
        StreamCoordinator coord = new() { StartLeadMs = 0 };
        (IMessageChannel ch, List<byte[]> sends, _) = Substitutes.RecordingChannel();
        StreamRunner runner = new("loop", Schedule(40, 0, 20), ch, loopCount: 0); // infinite
        TaskCompletionSource looped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.Looped += _ => looped.TrySetResult();
        coord.Add(runner);

        await coord.StartAllAsync();
        await looped.Task.WaitAsync(TimeSpan.FromSeconds(30));
        // The timeout is a deadlock guard: a stop that failed to cancel would await an endless run forever.
        await coord.StopAllAsync().WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(ExecutorState.Stopped, runner.State);
        Assert.True(sends.Count >= 2, $"Expected a full loop sent before the stop; saw {sends.Count}.");
    }

    #endregion
}
