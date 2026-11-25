using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SynapticLens.Core.Net;
using SynapticLens.Core.Tests.Common;
using SynapticLens.Core.Timing;

namespace SynapticLens.Core.Tests;

/// <summary>
/// The system timer is raised by the first running schedule and restored by the last, and a run holds it for
/// exactly as long as it runs — however it ends.
/// </summary>
/// <remarks>
/// A resolution never given back costs the whole machine power for as long as the app is open, and nothing shows
/// it: every send still looks fine. So the pairing is what is tested, against a counting double rather than the
/// real timer, whose resolution is the machine's and not this code's.
/// </remarks>
public class TimerResolutionTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    private static (TimerResolution Resolution, Func<int> Raised, Func<int> Restored) Counting()
    {
        int raised = 0;
        int restored = 0;
        return (new TimerResolution(() => raised++, () => restored++), () => raised, () => restored);
    }

    private static SendSchedule OneSlot()
        => new([new SendSlot(0, 0, [1])], 10, 0, 0, 0, []);

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void TheFirstHolderRaisesItAndTheLastRestoresIt()
    {
        (TimerResolution resolution, Func<int> raised, Func<int> restored) = Counting();

        IDisposable first = resolution.Acquire();
        IDisposable second = resolution.Acquire();
        Assert.Equal(1, raised()); // a second holder does not raise it again
        Assert.Equal(2, resolution.Holders);

        first.Dispose();
        Assert.Equal(0, restored()); // still held by the second

        second.Dispose();
        Assert.Equal(1, restored());
        Assert.Equal(0, resolution.Holders);
    }

    [Fact]
    public void ALeaseDisposedTwiceReleasesOnce()
    {
        (TimerResolution resolution, _, Func<int> restored) = Counting();
        IDisposable kept = resolution.Acquire();
        IDisposable twice = resolution.Acquire();

        twice.Dispose();
        twice.Dispose();

        Assert.Equal(0, restored()); // the second dispose did not steal the other holder's claim
        Assert.Equal(1, resolution.Holders);
        kept.Dispose();
    }

    [Fact]
    public void ItCanBeRaisedAgainAfterBeingRestored()
    {
        (TimerResolution resolution, Func<int> raised, Func<int> restored) = Counting();

        resolution.Acquire().Dispose();
        resolution.Acquire().Dispose();

        Assert.Equal(2, raised());
        Assert.Equal(2, restored());
    }

    [Fact]
    public async Task ARunHoldsTheResolutionWhileItSendsAndGivesItBackWhenItCompletes()
    {
        (TimerResolution resolution, _, Func<int> restored) = Counting();
        int heldDuringSend = -1;
        IMessageChannel channel = Substitute.For<IMessageChannel>();
        channel.SendAsync(Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                heldDuringSend = resolution.Holders;
                return SendResult.NoAck;
            });

        await new ScheduleExecutor(OneSlot(), channel, loopCount: 1, resolution)
            .RunAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(1, heldDuringSend);
        Assert.Equal(1, restored());
        Assert.Equal(0, resolution.Holders);
    }

    [Fact]
    public async Task ARunThatIsCancelledGivesItBack()
    {
        (TimerResolution resolution, _, Func<int> restored) = Counting();
        (IMessageChannel channel, _, _) = Substitutes.RecordingChannel();
        using CancellationTokenSource cts = new();
        ScheduleExecutor executor = new(OneSlot(), channel, loopCount: 0, resolution);
        TaskCompletionSource firstSend = new(TaskCreationOptions.RunContinuationsAsynchronously);
        executor.Sent += _ => firstSend.TrySetResult();

        // On the pool: a ten-millisecond cycle is waited out by spinning, and a channel that completes at once never
        // yields, so a run started on this thread would not hand control back to cancel it.
        CancellationToken token = cts.Token;
        Task run = Task.Run(() => executor.RunAsync(DateTimeOffset.UtcNow, token));
        await firstSend.Task.WaitAsync(TimeSpan.FromSeconds(30)); // the run is under way and holding it
        await cts.CancelAsync();
        await run;

        Assert.Equal(ExecutorState.Stopped, executor.State);
        Assert.Equal(1, restored());
    }

    [Fact]
    public async Task ARunThatFaultsGivesItBack()
    {
        (TimerResolution resolution, _, Func<int> restored) = Counting();
        IMessageChannel channel = Substitute.For<IMessageChannel>();
        channel.SendAsync(Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Throws(new IOException("peer reset"));

        await new ScheduleExecutor(OneSlot(), channel, loopCount: 1, resolution)
            .RunAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(1, restored());
        Assert.Equal(0, resolution.Holders);
    }

    #endregion
}
