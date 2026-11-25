using NSubstitute;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Core.Refusals;
using SynapticLens.Core.Streaming;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Simulator.Models;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Simulator.Tests;

/// <summary>
/// Guards the stream run lifecycle against orphaned runners: a runner that is still sending but that
/// nothing points at any more, so it can't be stopped and its messages arrive with no owning stream.
/// </summary>
public class StreamLifecycleTests
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();
    private const string Adt =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|M1|P|2.5\rEVN|A01|20240101120000\rPID|1||1\rPV1|1|I|WARD\r";

    #endregion

    #region Non-Public Properties/Methods

    private StreamInstance NewInstance()
        => new("s1", Guid.NewGuid(), "s", "t1", _parser.ParseFile(Adt),
            [], []);

    /// <summary>
    /// A manager wired to fake transport/codec, plus a counter of how many channels it opened — one per
    /// runner it creates, which is how we detect a second runner being spun up behind the first.
    /// </summary>
    private (StreamManager Mgr, string TemplateId, Func<int> ChannelsOpened) SeedStartable()
    {
        int opened = 0;
        ITransportChannel channel = new ScriptedChannel();

        ITransportEndpoint endpoint = Substitute.For<ITransportEndpoint>();
        endpoint.Role.Returns(TransportRole.Client);
        endpoint.OpenAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            opened++;
            return Task.FromResult(channel);
        });

        IHl7Codec codec = Substitute.For<IHl7Codec>();
        codec.SendAsync(Arg.Any<ITransportChannel>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SendResult(AckCode.AA, null)));

        StreamManager manager = new(_ => endpoint, _ => codec);
        StreamTemplate t = manager.RegisterTemplate("adt.hl7", _parser.ParseFile(Adt), []);
        return (manager, t.TemplateId, () => opened);
    }

    private static StreamInstance Scheduled(StreamManager manager, string templateId, Guid workspaceId)
    {
        StreamInstance inst = manager.CreateInstance(workspaceId, templateId, "a", []);
        // >= the 200ms worker threshold, so this stays on the in-process StreamRunner path.
        manager.BuildSchedule(inst.StreamId, new ReplayOptions { Mode = TimingMode.FixedRate, FixedRateHz = 1, LoopCount = 0 });
        manager.SetTransport(inst.StreamId, new TransportOptions { Role = TransportRole.Client, Host = "127.0.0.1", Port = 1234 });
        return inst;
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// A run that finishes as a pause lands is reported Complete, not Paused.
    /// </summary>
    /// <remarks>
    /// The run reports on its own thread, so its completion can land anywhere inside a pause. Landing between the
    /// pause reading Running and writing Paused left a finished stream reading Paused — live, so a start was a
    /// no-op and nothing short of a stop would recover it. The runnable raises its completion from inside its own
    /// pause, which is the latest point a pause can still be in progress, so the order is fixed rather than
    /// hoped for: whatever the run reports in answer to a pause has to stand.
    /// </remarks>
    [Fact]
    public async Task ARunThatFinishesAsAPauseLandsIsReportedComplete()
    {
        await using StreamInstance inst = NewInstance();
        IStreamRunnable runnable = Substitute.For<IStreamRunnable>();
        runnable.When(r => r.Pause()).Do(_ => runnable.Completed += Raise.Event<Action>());
        await inst.StartAsync(runnable, DateTimeOffset.UtcNow);

        inst.Pause();

        Assert.Equal(StreamStatus.Complete, inst.Status);
    }

    /// <summary>
    /// A run that fails as a resume lands is reported as the failure, not as Running.
    /// </summary>
    /// <remarks>
    /// The same ordering on the way out of a pause. A stream reading Running over a run that has failed shows no
    /// reason and refuses nothing, and the failure the operator needs is the one thing missing from the listing.
    /// </remarks>
    [Fact]
    public async Task ARunThatFailsAsAResumeLandsIsReportedAsTheFailure()
    {
        await using StreamInstance inst = NewInstance();
        IStreamRunnable runnable = Substitute.For<IStreamRunnable>();
        runnable.When(r => r.Resume())
            .Do(_ => runnable.Errored += Raise.Event<Action<Exception>>(new IOException("peer reset")));
        await inst.StartAsync(runnable, DateTimeOffset.UtcNow);
        inst.Pause();

        inst.Resume();

        Assert.Equal(StreamStatus.Error, inst.Status);
        Assert.Equal("peer reset", inst.Failure?.Detail);
    }

    [Fact]
    public async Task RestartingAnInstanceStopsThePreviousRunnerInsteadOfOrphaningIt()
    {
        StreamInstance inst = NewInstance();
        IStreamRunnable first = Substitute.For<IStreamRunnable>();
        IStreamRunnable second = Substitute.For<IStreamRunnable>();

        await inst.StartAsync(first, DateTimeOffset.UtcNow);
        await inst.StartAsync(second, DateTimeOffset.UtcNow);

        // Without this the first runner keeps sending — still wired to the instance's events, but
        // unreachable, since the instance now points at `second`.
        await first.Received(1).StopAsync();
    }

    /// <summary>
    /// Taking a second endpoint releases the first rather than orphaning it.
    /// </summary>
    /// <remarks>
    /// The socket counterpart of the runnable rule above, and reachable the same way. A stream keeps its
    /// endpoint until it is stopped, and neither <c>Complete</c> nor <c>Error</c> is a state Start refuses — so
    /// restarting a finished stream reaches the bind or the dial again while the first one is still held.
    /// Overwriting it there leaves a socket with nothing pointing at it, which for a Server-role stream means a
    /// port still bound that nothing can give back. Reached from a second start landing during a dial too,
    /// which the status guard cannot see because a dialling stream is still <c>Scheduled</c>.
    /// </remarks>
    [Fact]
    public async Task TakingASecondEndpointReleasesTheFirstInsteadOfOrphaningIt()
    {
        await using StreamInstance inst = NewInstance();
        ITransportEndpoint first = Substitute.For<ITransportEndpoint>();
        ITransportEndpoint second = Substitute.For<ITransportEndpoint>();
        CancellationTokenSource firstHold = new();

        // Captured before the hand-over, because releasing disposes the source and the Token getter throws
        // after that — the reason the manager reads its token once, up front, as well.
        CancellationToken firstToken = firstHold.Token;

        await inst.HoldEndpointAsync(first, firstHold);
        await inst.HoldEndpointAsync(second, new CancellationTokenSource());

        await first.Received(1).DisposeAsync();
        await second.DidNotReceive().DisposeAsync();

        // And the superseded start is told, rather than left waiting on a bind or a dial that no longer has an
        // owner: cancelling is what lets it unwind through its own quiet exit.
        Assert.True(firstToken.IsCancellationRequested);
    }

    [Fact]
    public async Task StartingAnAlreadyRunningStreamDoesNotSpinUpASecondRunner()
    {
        (StreamManager manager, string tid, Func<int> channelsOpened) = SeedStartable();
        StreamInstance inst = Scheduled(manager, tid, Guid.NewGuid());

        await manager.StartAsync(inst.StreamId);
        await manager.StartAsync(inst.StreamId); // double-click ▶

        Assert.Equal(1, channelsOpened());
        await manager.DisposeAsync();
    }

    [Fact]
    public async Task StartAllSkipsStreamsThatAreAlreadyRunning()
    {
        (StreamManager manager, string tid, Func<int> channelsOpened) = SeedStartable();
        Guid workspaceId = Guid.NewGuid();
        StreamInstance inst = Scheduled(manager, tid, workspaceId);

        await manager.StartAsync(inst.StreamId); // started individually...
        await manager.StartAllAsync(workspaceId);         // ...then Start All — must not re-run it

        Assert.Equal(1, channelsOpened());
        await manager.DisposeAsync();
    }

    [Fact]
    public async Task RemovingAStreamDeregistersItFromTheCoordinator()
    {
        (StreamManager manager, string tid, Func<int> _) = SeedStartable();
        StreamInstance inst = Scheduled(manager, tid, Guid.NewGuid());
        await manager.StartAsync(inst.StreamId);

        await manager.RemoveAsync(inst.StreamId);

        // The instance is gone from the registry, so nothing in the UI can reach it — the coordinator must
        // not still be holding (and able to re-start) its runner.
        Assert.Null(manager.Get(inst.StreamId));
        Assert.Empty(manager.ListByWorkspace(inst.WorkspaceId));
        await manager.DisposeAsync();
    }

    /// <summary>
    /// A schedule the builder rejected must not be startable — the warning has to stop the run, not decorate it.
    /// </summary>
    /// <remarks>
    /// Here rather than with the builder tests because the guarantee is about <see cref="StreamManager"/>
    /// refusing to start, not about how the schedule was computed.
    /// </remarks>
    [Fact]
    public async Task AScheduleWithABlockingWarningCannotBeStarted()
    {
        StreamManager manager = new();
        StreamTemplate template = manager.RegisterTemplate("single.hl7", _parser.ParseFile(Adt), []);
        StreamInstance inst = manager.CreateInstance(Guid.NewGuid(), template.TemplateId, "s", []);

        // Single message + timestamp-delta -> Error-severity warning.
        manager.BuildSchedule(inst.StreamId, new ReplayOptions { Mode = TimingMode.TimestampDelta });
        manager.SetTransport(inst.StreamId, new TransportOptions());

        InvalidStateRefusal ex =
            await Assert.ThrowsAsync<InvalidStateRefusal>(() => manager.StartAsync(inst.StreamId));
        Assert.Contains("blocking", ex.Message, StringComparison.OrdinalIgnoreCase);
        await manager.DisposeAsync();
    }

    /// <summary>
    /// A stream with no schedule is refused as a state it can leave, and the refusal says how.
    /// </summary>
    [Fact]
    public async Task AnUnscheduledStreamIsRefusedAsItsState()
    {
        StreamManager manager = new();
        StreamTemplate template = manager.RegisterTemplate("single.hl7", _parser.ParseFile(Adt), []);
        StreamInstance inst = manager.CreateInstance(Guid.NewGuid(), template.TemplateId, "s", []);

        InvalidStateRefusal ex = await Assert.ThrowsAsync<InvalidStateRefusal>(() => manager.StartAsync(inst.StreamId));

        Assert.Equal("Build a schedule for 's' before starting.", ex.Message);
        await manager.DisposeAsync();
    }

    /// <summary>
    /// Every operation that looks a stream up by id names the id it could not find.
    /// </summary>
    /// <remarks>
    /// A dictionary indexer answers an unknown key with the framework's own sentence about keys, which is neither
    /// written for a user nor a refusal the host can recognize as one.
    /// </remarks>
    [Fact]
    public async Task AnUnknownStreamIsRefusedAsNotFoundByEveryLookup()
    {
        StreamManager manager = new();

        Assert.Equal("Unknown stream 'nope'.",
            (await Assert.ThrowsAsync<NotFoundRefusal>(() => manager.StartAsync("nope"))).Message);
        Assert.Equal("Unknown stream 'nope'.",
            Assert.Throws<NotFoundRefusal>(() => manager.BuildSchedule("nope", new ReplayOptions())).Message);
        Assert.Equal("Unknown stream 'nope'.",
            Assert.Throws<NotFoundRefusal>(() => manager.SetTransport("nope", new TransportOptions())).Message);
        await manager.DisposeAsync();
    }

    /// <summary>
    /// Creating a stream from a template that is not registered names the template.
    /// </summary>
    [Fact]
    public async Task CreatingFromAnUnknownTemplateIsRefusedAsNotFound()
    {
        StreamManager manager = new();

        NotFoundRefusal ex = Assert.Throws<NotFoundRefusal>(
            () => manager.CreateInstance(Guid.NewGuid(), "no-such-template", "s", []));

        Assert.Equal("Unknown template 'no-such-template'.", ex.Message);
        await manager.DisposeAsync();
    }

    #endregion
}
