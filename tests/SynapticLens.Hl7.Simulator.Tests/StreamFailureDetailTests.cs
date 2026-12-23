using NSubstitute;
using SynapticLens.Core.Failures;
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
/// A failed stream keeps the reason it failed, on its descriptor, until it is started again or stopped.
/// </summary>
/// <remarks>
/// The Receiver has always held this — <c>ReceiverEndpoint.Failure</c>, returned in <c>ReceiverDescriptor</c> — and
/// the Simulator only raised <see cref="StreamManager.StreamErrored"/> and forgot, so a listing refreshed after the
/// event had nothing to show. A failed Client dial is the case it matters for: the stream ends
/// <see cref="StreamStatus.Stopped"/>, not <see cref="StreamStatus.Error"/>, so without the reason the row reads as
/// though the operator had stopped it.
/// <para>
/// One test per place a failure is reported, because they are separate code paths — a dial, a bind, a peer
/// connecting and a run that faults — and a reason recorded at three of them is the defect this guards.
/// </para>
/// <para>
/// A reason keeps its name where it has one, which is what lets the row say it in the reader's language, and
/// keeps its text either way: the text is all an operating-system failure has.
/// </para>
/// </remarks>
public class StreamFailureDetailTests
{
    #region Non-Public Data Members

    private const string Adt =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|M1|P|2.5\rEVN|A01|20240101120000\rPID|1||1\rPV1|1|I|WARD\r";

    #endregion

    #region Non-Public Properties/Methods

    private static TransportOptions Client()
        => new() { Protocol = Protocol.Tcp, Role = TransportRole.Client, Host = "127.0.0.1", Port = 9, Framing = Framing.Mllp };

    private static TransportOptions Server()
        => new() { Protocol = Protocol.Tcp, Role = TransportRole.Server, Port = 0, Framing = Framing.Mllp };

    private static ITransportEndpoint Refuses(Exception failure)
    {
        ITransportEndpoint endpoint = Substitute.For<ITransportEndpoint>();
        endpoint.Role.Returns(TransportRole.Client);
        endpoint.OpenAsync(Arg.Any<CancellationToken>()).Returns<Task<ITransportChannel>>(_ => throw failure);
        return endpoint;
    }

    private static ITransportEndpoint Connects()
    {
        ITransportEndpoint endpoint = Substitute.For<ITransportEndpoint>();
        endpoint.Role.Returns(TransportRole.Client);
        endpoint.OpenAsync(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult<ITransportChannel>(new ScriptedChannel()));
        return endpoint;
    }

    /// <summary>
    /// A Server-role endpoint whose bind reports <paramref name="boundPort"/>, and which hands its handler a peer at
    /// once when <paramref name="peerConnects"/> is set.
    /// </summary>
    private static ITransportEndpoint Listener(Task<int> boundPort, bool peerConnects = false)
    {
        ITransportEndpoint endpoint = Substitute.For<ITransportEndpoint>();
        endpoint.Role.Returns(TransportRole.Server);
        endpoint.ListeningPort.Returns(boundPort);
        endpoint
            .ListenAsync(Arg.Any<Func<ITransportChannel, CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(ci => peerConnects
                ? ci.Arg<Func<ITransportChannel, CancellationToken, Task>>()(new ScriptedChannel(), ci.Arg<CancellationToken>())
                : Task.Delay(Timeout.Infinite, ci.Arg<CancellationToken>()));
        return endpoint;
    }

    private static IHl7Codec Acking()
    {
        IHl7Codec codec = Substitute.For<IHl7Codec>();
        codec.SendAsync(Arg.Any<ITransportChannel>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new SendResult(AckCode.AA, null)));
        return codec;
    }

    private static IHl7Codec FailsToSend(Exception failure)
    {
        IHl7Codec codec = Substitute.For<IHl7Codec>();
        codec.SendAsync(Arg.Any<ITransportChannel>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
            .Returns<Task<SendResult>>(_ => throw failure);
        return codec;
    }

    /// <summary>
    /// A manager holding one built, startable stream over the given endpoints and codecs.
    /// </summary>
    private static (StreamManager Manager, string StreamId) Seeded(
        TransportOptions transport,
        Func<TransportOptions, ITransportEndpoint> endpoints,
        Func<TransportOptions, IHl7Codec>? codecs = null)
    {
        StreamManager manager = new(endpoints, codecs ?? (_ => Acking()));
        StreamTemplate template = manager.RegisterTemplate("t", new Hl7Parser().ParseFile(Adt), []);
        StreamInstance inst = manager.CreateInstance(Guid.NewGuid(), template.TemplateId, "s", []);
        // >= the 200ms worker threshold, so this stays on the in-process path.
        manager.BuildSchedule(inst.StreamId, new ReplayOptions { Mode = TimingMode.FixedRate, FixedRateHz = 1, LoopCount = 1 });
        manager.SetTransport(inst.StreamId, transport);
        return (manager, inst.StreamId);
    }

    private static StreamDescriptor Described(StreamManager manager, string streamId)
        => manager.Get(streamId)!.Descriptor;

    /// <summary>
    /// An exception that records what its stream's descriptor says each time its message is read.
    /// </summary>
    private sealed class WatchingException : Exception
    {
        #region Non-Public Data Members

        private readonly StreamInstance _watched;

        #endregion

        #region Non-Public Properties/Methods

        #endregion

        #region Public Interface

        public WatchingException(string message, StreamInstance watched)
            : base(message)
            => _watched = watched;

        public List<(StreamStatus Status, FailureReason? Failure)> Seen { get; } = [];

        public override string Message
        {
            get
            {
                StreamDescriptor now = _watched.Descriptor;
                Seen.Add((now.Status, now.Failure));
                return base.Message;
            }
        }

        #endregion
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task ADialThatFailsKeepsItsNamedReasonAfterTheStopItTriggers()
    {
        // The failed dial stops the stream before reporting, so a reason cleared by that stop — or recorded before
        // it — would be gone by the time anything reads the listing.
        (StreamManager manager, string streamId) = Seeded(
            Client(),
            _ => Refuses(new TransportFailureException(
                "ConnectFailed",
                "Could not connect to 127.0.0.1:9 after retries.",
                new Dictionary<string, string> { ["host"] = "127.0.0.1", ["port"] = "9" })));
        await using StreamManager owned = manager;

        await Assert.ThrowsAsync<TransportFailureException>(
            () => manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10)));

        StreamDescriptor described = Described(manager, streamId);
        FailureReason failure = Assert.IsType<FailureReason>(described.Failure);
        Assert.Equal("ConnectFailed", failure.Kind);
        Assert.Equal(new Dictionary<string, string> { ["host"] = "127.0.0.1", ["port"] = "9" }, failure.Params);
        Assert.Equal("Could not connect to 127.0.0.1:9 after retries.", failure.Detail);
        Assert.Equal(StreamStatus.Stopped, described.Status);
    }

    [Fact]
    public async Task ABindThatFailsKeepsItsReason()
    {
        TaskCompletionSource<int> bind = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bind.SetException(new InvalidOperationException("address already in use"));
        (StreamManager manager, string streamId) = Seeded(Server(), _ => Listener(bind.Task));
        await using StreamManager owned = manager;

        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10)));

        // The operating system's text, already in the reader's language, so it travels unnamed.
        FailureReason failure = Assert.IsType<FailureReason>(Described(manager, streamId).Failure);
        Assert.Null(failure.Kind);
        Assert.Empty(failure.Params);
        Assert.Equal("address already in use", failure.Detail);
    }

    [Fact]
    public async Task AFailureOnceAPeerConnectsKeepsItsReason()
    {
        // Past the start there is no caller left to throw to, so the event and the descriptor are the only places
        // this failure reaches at all.
        (StreamManager manager, string streamId) = Seeded(
            Server(),
            _ => Listener(Task.FromResult(51000), peerConnects: true),
            _ => throw new InvalidOperationException("no codec for this connection"));
        await using StreamManager owned = manager;

        await manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10));
        await Wait.Until(() => Described(manager, streamId).Failure is not null, 10_000);

        Assert.Equal("no codec for this connection", Described(manager, streamId).Failure?.Detail);
    }

    [Fact]
    public async Task ARunThatFaultsKeepsItsReasonAndReportsError()
    {
        (StreamManager manager, string streamId) = Seeded(
            Client(), _ => Connects(), _ => FailsToSend(new IOException("An existing connection was forcibly closed.")));
        await using StreamManager owned = manager;

        await manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10));
        await Wait.Until(() => Described(manager, streamId).Status == StreamStatus.Error, 10_000);

        Assert.Equal("An existing connection was forcibly closed.", Described(manager, streamId).Failure?.Detail);
    }

    [Fact]
    public async Task APeerThatClosesBeforeAcknowledgingEndsTheStreamInErrorByName()
    {
        // The Receiver's peer close, from the sending side: the real codec reads the close where it waits for the
        // ACK. Read as NoAck instead, this one-message stream would report its message sent and end Complete.
        (StreamManager manager, string streamId) = Seeded(Client(), _ => Connects(), _ => new MllpCodec());
        await using StreamManager owned = manager;

        await manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10));
        await Wait.Until(() => Described(manager, streamId).Status is StreamStatus.Error or StreamStatus.Complete, 10_000);

        StreamDescriptor described = Described(manager, streamId);
        Assert.Equal(StreamStatus.Error, described.Status);
        FailureReason failure = Assert.IsType<FailureReason>(described.Failure);
        Assert.Equal("PeerClosed", failure.Kind);
        Assert.Equal(new Dictionary<string, string> { ["remote"] = "in-memory" }, failure.Params);
    }

    [Fact]
    public async Task EachFailureIsStillReportedExactlyOnce()
    {
        // Recording the reason routes every report through the instance; the event must not fire twice for it.
        (StreamManager manager, string streamId) = Seeded(
            Client(), _ => Connects(), _ => FailsToSend(new IOException("send failed")));
        await using StreamManager owned = manager;
        List<Exception> reported = [];
        manager.StreamErrored += (_, ex) => reported.Add(ex);

        await manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10));
        await Wait.Until(() => reported.Count > 0, 10_000);
        // Awaiting the stop waits out the run, so any second report on the same failure has already landed.
        await manager.StopAsync(streamId);

        Assert.Equal("send failed", Assert.Single(reported).Message);
    }

    [Fact]
    public async Task StartingAgainClearsTheReason()
    {
        // A reason describes the attempt that failed, so the next attempt must not go on showing it — a stream
        // that then connects and runs would otherwise read as failing.
        int dials = 0;
        (StreamManager manager, string streamId) = Seeded(
            Client(), _ => Interlocked.Increment(ref dials) == 1 ? Refuses(new IOException("refused")) : Connects());
        await using StreamManager owned = manager;

        await Assert.ThrowsAsync<IOException>(() => manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.NotNull(Described(manager, streamId).Failure);

        await manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Null(Described(manager, streamId).Failure);
    }

    [Fact]
    public async Task StoppingClearsTheReason()
    {
        // The Receiver clears its reason on stop, and the operator stopping a failed stream is acknowledging it.
        (StreamManager manager, string streamId) = Seeded(
            Client(), _ => Connects(), _ => FailsToSend(new IOException("send failed")));
        await using StreamManager owned = manager;

        await manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10));
        await Wait.Until(() => Described(manager, streamId).Failure is not null, 10_000);

        await manager.StopAsync(streamId);

        Assert.Null(Described(manager, streamId).Failure);
    }

    [Fact]
    public async Task AStartRefusedBeforeItAttemptsAnythingLeavesTheReasonStanding()
    {
        // A refusal is not an attempt, so it has not replaced the failure the reason describes.
        (StreamManager manager, string streamId) = Seeded(Client(), _ => Refuses(new IOException("refused")));
        await using StreamManager owned = manager;
        await Assert.ThrowsAsync<IOException>(() => manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10)));

        // One message cannot be replayed by its timestamps, so this schedule carries a blocking warning and the
        // start is refused before it dials.
        manager.BuildSchedule(streamId, new ReplayOptions { Mode = TimingMode.TimestampDelta });
        await Assert.ThrowsAsync<InvalidStateRefusal>(() => manager.StartAsync(streamId));

        Assert.Equal("refused", Described(manager, streamId).Failure?.Detail);
    }

    /// <summary>
    /// A faulted run is never seen in <see cref="StreamStatus.Error"/> without the reason it faulted.
    /// </summary>
    /// <remarks>
    /// The window this closes is a few statements wide and was only ever hit by a reader on another thread, so a
    /// sleep or a poll cannot test it. Instead it is driven from a callback raised synchronously <em>inside</em> it:
    /// reading the reason calls the exception's <see cref="Exception.Message"/>, and this exception's getter looks at
    /// the stream while that is happening. Setting the status first and the reason second — the order this guards
    /// against — is caught there every time, as <see cref="StreamStatus.Error"/> with no reason beside it.
    /// </remarks>
    [Fact]
    public async Task AFaultedRunIsNeverSeenInErrorWithoutItsReason()
    {
        StreamInstance inst = new("s", Guid.NewGuid(), "s", "t", new Hl7Parser().ParseFile(Adt), [], []);
        IStreamRunnable runnable = Substitute.For<IStreamRunnable>();
        await inst.StartAsync(runnable, DateTimeOffset.UtcNow);
        List<Exception> reported = [];
        inst.Errored += (_, ex) => reported.Add(ex);
        WatchingException failure = new("connection reset", inst);

        runnable.Errored += Raise.Event<Action<Exception>>(failure);

        Assert.NotEmpty(failure.Seen);
        Assert.DoesNotContain(failure.Seen, seen => seen.Status == StreamStatus.Error && seen.Failure is null);
        Assert.Equal(StreamStatus.Error, inst.Descriptor.Status);
        Assert.Equal("connection reset", inst.Descriptor.Failure?.Detail);
        Assert.Same(failure, Assert.Single(reported));
    }

    #endregion
}
