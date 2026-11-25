using NSubstitute;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Simulator.Models;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Simulator.Tests;

/// <summary>
/// What a Server-role stream tells the operator while it waits for a peer.
/// </summary>
/// <remarks>
/// The port has to be knowable before anything connects, because the peer needs it in order to connect at all.
/// A start that did not return until that connection arrived would withhold it, so starting returns on bind, and
/// these pin both halves — the port is published, and the start answers.
/// </remarks>
public class ServerRoleStreamTests
{
    #region Non-Public Data Members

    private const string Adt =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|M1|P|2.5\rEVN|A01|20240101120000\rPID|1||1\rPV1|1|I|WARD\r";

    // Two messages, so the schedule has a slot at offset 0 and another a second later — one slot cannot tell a
    // start-time epoch from a connect-time one, because both fire it immediately.
    private const string TwoMessages = Adt +
        "MSH|^~\\&|App|Fac|R|RF|20240101120001||ADT^A01|M2|P|2.5\rEVN|A01|20240101120001\rPID|1||2\rPV1|1|I|WARD\r";

    // The granularity of the platform timer. A slot may fire a tick early without the schedule being wrong.
    private const double TimerResolutionMs = 16d;

    #endregion

    #region Non-Public Properties/Methods

    private static TransportOptions Listening()
        => new()
        {
            Protocol = Protocol.Tcp,
            Role = TransportRole.Server,
            Port = 0,
            Framing = Framing.Mllp,
        };

    /// <summary>
    /// A codec that acknowledges at once, optionally recording when each send happened.
    /// </summary>
    /// <remarks>
    /// Substituted rather than real because these tests are about the stream's lifecycle, not about framing: a
    /// real <c>MllpCodec</c> over an in-memory channel would wait out its ACK timeout, since nothing on the far
    /// end answers.
    /// </remarks>
    private static IHl7Codec Acking(List<DateTimeOffset>? sentAt = null)
    {
        IHl7Codec codec = Substitute.For<IHl7Codec>();
        codec.SendAsync(Arg.Any<ITransportChannel>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                sentAt?.Add(DateTimeOffset.UtcNow);
                return Task.FromResult(new SendResult(AckCode.AA, null));
            });
        return codec;
    }

    /// <summary>
    /// A Server-role endpoint that binds at once and then stays listening until it is disposed.
    /// </summary>
    /// <remarks>
    /// Substituted rather than <c>InMemoryTransport</c> because the claim under test is what a stop
    /// <em>releases</em>, and only a substitute can be asked whether it was disposed. <c>ListenAsync</c> answers
    /// with a task that ends on cancellation, the shape every real transport's has.
    /// </remarks>
    private static ITransportEndpoint BoundListener()
        => ListenerBinding(Task.FromResult(51000));

    /// <summary>
    /// The same, but reporting its port only when <paramref name="boundPort"/> does — so a test can act while
    /// the stream is still coming up.
    /// </summary>
    private static ITransportEndpoint ListenerBinding(Task<int> boundPort)
    {
        ITransportEndpoint endpoint = Substitute.For<ITransportEndpoint>();
        endpoint.Role.Returns(TransportRole.Server);
        endpoint.ListeningPort.Returns(boundPort);
        endpoint
            .ListenAsync(Arg.Any<Func<ITransportChannel, CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(ci => Task.Delay(Timeout.Infinite, ci.Arg<CancellationToken>()));
        return endpoint;
    }

    /// <summary>
    /// A manager with one built, startable stream bound to the given transport.
    /// </summary>
    private static (StreamManager Manager, string StreamId) Seeded(
        TransportOptions transport,
        Func<TransportOptions, ITransportEndpoint>? endpoints = null,
        IHl7Codec? codec = null,
        string source = Adt,
        TimeSpan? bindTimeout = null)
    {
        StreamManager manager = endpoints is null
            ? new(bindTimeout: bindTimeout)
            : new(endpoints, codec is null ? null : _ => codec, bindTimeout);
        StreamTemplate template = manager.RegisterTemplate("t", new Hl7Parser().ParseFile(source), []);
        StreamInstance inst = manager.CreateInstance(Guid.NewGuid(), template.TemplateId, "s", []);
        // >= the 200ms worker threshold, so this stays on the in-process path that acquires a channel here.
        manager.BuildSchedule(inst.StreamId, new ReplayOptions { Mode = TimingMode.FixedRate, FixedRateHz = 1, LoopCount = 1 });
        manager.SetTransport(inst.StreamId, transport);
        return (manager, inst.StreamId);
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// Starting a Server-role stream answers once it is listening, not once somebody dials in.
    /// </summary>
    /// <remarks>
    /// The regression test for a start that hung: <c>POST /api/streams/{id}/start</c> awaited the first accepted
    /// client, so the request did not return until a peer connected — and the peer needed the port that request
    /// was holding. The Receiver has always behaved correctly here, which made this a parity defect as much as a
    /// bug. In memory rather than on a socket because the awkward case is precisely "nobody connects".
    /// </remarks>
    [Fact]
    public async Task StartingAServerRoleStreamReturnsOnceItIsListening()
    {
        InMemoryTransport listener = InMemoryTransport.Listener();
        (StreamManager manager, string streamId) = Seeded(Listening(), _ => listener);
        await using StreamManager owned = manager;

        // The timeout is a deadlock guard, not a timing claim: before the fix this never returns at all.
        await manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(StreamStatus.Listening, manager.Get(streamId)!.Descriptor.Status);
        Assert.NotNull(manager.Get(streamId)!.Descriptor.BoundPort);
    }

    /// <summary>
    /// A peer attaching promotes a Server-role stream out of Listening.
    /// </summary>
    /// <remarks>
    /// The status is <em>captured when the send is reported</em> rather than polled for afterwards, and that is
    /// the whole of what makes this test deterministic. The first send promotes Listening to Running, and with
    /// this one-message source the schedule then completes and overwrites it with Complete — so Running exists
    /// only between two consecutive handler invocations, which with a substituted codec is microseconds. Polling
    /// at 25ms for that was racing a state that had usually already gone, and no timeout could fix it: a longer
    /// guard buys more chances to observe a state, not a longer state to observe.
    /// </remarks>
    [Fact]
    public async Task AConnectingPeerMovesTheStreamToRunning()
    {
        InMemoryTransport listener = InMemoryTransport.Listener();
        (StreamManager manager, string streamId) = Seeded(Listening(), _ => listener, Acking());
        await using StreamManager owned = manager;

        // Latched on the first send, so a later transition cannot overwrite what this test is about.
        StreamStatus? statusWhenSent = null;
        manager.Get(streamId)!.MessageSent += (instance, _) => statusWhenSent ??= instance.Status;

        await manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10));

        _ = await listener.ConnectAsync();

        await Wait.Until(() => statusWhenSent is not null);
        Assert.Equal(StreamStatus.Running, statusWhenSent);
    }

    /// <summary>
    /// The schedule replays from the moment the peer attaches, not from when the operator pressed start.
    /// </summary>
    /// <remarks>
    /// A slot fires at <c>epoch + offset</c>. Keeping the start-time epoch would mean a peer that connects a
    /// while later receives every slot inside the elapsed gap at once — a burst that misrepresents the trace this
    /// tool exists to replay. Asserted as a lower bound only: the second slot must not arrive *early*. How long
    /// it actually takes belongs to the machine.
    /// </remarks>
    [Fact]
    public async Task TheScheduleRunsFromWhenThePeerConnectedRatherThanFromStart()
    {
        List<DateTimeOffset> sends = [];
        InMemoryTransport listener = InMemoryTransport.Listener();
        (StreamManager manager, string streamId) = Seeded(Listening(), _ => listener, Acking(sends), TwoMessages);
        await using StreamManager owned = manager;
        await manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10));

        // A gap the start-time epoch would swallow: with it, the 1s slot would already be due on connect.
        await Task.Delay(400);
        DateTimeOffset connectedAt = DateTimeOffset.UtcNow;
        _ = await listener.ConnectAsync();

        await Wait.Until(() => sends.Count >= 2);
        Assert.InRange((sends[1] - connectedAt).TotalMilliseconds, 1000d - TimerResolutionMs, double.MaxValue);
    }

    [Fact]
    public async Task AServerRoleStreamPublishesItsPortBeforeAnyPeerConnects()
    {
        (StreamManager manager, string streamId) = Seeded(Listening());
        await using StreamManager owned = manager;

        TaskCompletionSource<int> announced = new(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.StreamListening += inst => announced.TrySetResult(inst.BoundPort ?? 0);

        // Awaited now that it returns on bind. Subscribing first still matters: the event fires during the
        // start, so a subscription taken afterwards would miss it. The timeout is a deadlock guard — without
        // one, a regression to the old blocking start hangs the whole run instead of failing this test.
        await manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10));

        int port = await announced.Task.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.NotEqual(0, port);
        Assert.Equal(port, manager.Get(streamId)!.Descriptor.BoundPort);

        // And it is a port something can actually reach — a number nothing connects to would pass a weaker test.
        await using TcpTransport peer = new(new TransportOptions
        {
            Protocol = Protocol.Tcp,
            Role = TransportRole.Client,
            Host = "127.0.0.1",
            Port = port,
        });
        await using ITransportChannel ch = await peer.OpenAsync();

        Assert.True(ch.IsConnected);
    }

    [Fact]
    public async Task AClientRoleStreamAnnouncesNothing()
    {
        // A client binds nothing, so there is no port to announce and no listener to wait on — and its
        // ListeningPort never completes, so waiting on it would hang the start forever. The endpoint is a
        // substitute because the claim is about which branch StreamManager takes, not about TCP: dialling a dead
        // port for real sits through the whole connect backoff and tests somebody else's code.
        ITransportEndpoint dialsOut = Substitute.For<ITransportEndpoint>();
        dialsOut.Role.Returns(TransportRole.Client);
        dialsOut.OpenAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<ITransportChannel>(new ScriptedChannel()));
        dialsOut.ListeningPort.Returns(new TaskCompletionSource<int>().Task); // as a real client's never completes

        StreamManager manager = new(_ => dialsOut);
        await using StreamManager owned = manager;
        StreamTemplate template = manager.RegisterTemplate("t", new Hl7Parser().ParseFile(Adt), []);
        StreamInstance inst = manager.CreateInstance(Guid.NewGuid(), template.TemplateId, "s", []);
        manager.BuildSchedule(inst.StreamId, new ReplayOptions { Mode = TimingMode.FixedRate, FixedRateHz = 1, LoopCount = 1 });
        manager.SetTransport(inst.StreamId, new TransportOptions
        {
            Protocol = Protocol.Tcp,
            Role = TransportRole.Client,
            Host = "127.0.0.1",
            Port = 1234,
            Framing = Framing.Mllp,
        });

        bool announced = false;
        manager.StreamListening += _ => announced = true;

        await manager.StartAsync(inst.StreamId).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.False(announced);
        Assert.Null(manager.Get(inst.StreamId)!.Descriptor.BoundPort);
    }

    /// <summary>
    /// Stopping a stream that is bound and waiting for a peer says so.
    /// </summary>
    /// <remarks>
    /// The Receiver's twin: there, a stop overlapping a start reported <c>Error</c>; here, a stop of a
    /// <see cref="StreamStatus.Listening"/> stream reported nothing at all, because only Running and Paused
    /// were promoted to Stopped — so a stream the operator had stopped went on claiming to be listening. Two
    /// directions of one capability, and both are about a stop that does not say what it did.
    /// </remarks>
    [Fact]
    public async Task StoppingAStreamThatIsStillWaitingForAPeerReportsStopped()
    {
        (StreamManager manager, string streamId) = Seeded(Listening(), _ => BoundListener());
        await using StreamManager owned = manager;
        await manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(StreamStatus.Listening, manager.Get(streamId)!.Status);

        await manager.StopAsync(streamId);

        Assert.Equal(StreamStatus.Stopped, manager.Get(streamId)!.Status);
    }

    /// <summary>
    /// And the status is true, because the stop releases the socket the status is about.
    /// </summary>
    /// <remarks>
    /// The half without which the one above would be a lie. Nothing released the listening endpoint or the
    /// token holding its accepted channels open — both were locals of the method that bound them — so a
    /// Server-role stream kept its port for the life of the process, and a second run of the same configuration
    /// met its own abandoned socket.
    /// </remarks>
    [Fact]
    public async Task StoppingAListeningStreamReleasesTheEndpointItBound()
    {
        ITransportEndpoint listener = BoundListener();
        (StreamManager manager, string streamId) = Seeded(Listening(), _ => listener);
        await using StreamManager owned = manager;
        await manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10));

        await manager.StopAsync(streamId);

        await listener.Received(1).DisposeAsync();

        // The port goes with the socket. `BoundPort` says it is null when the stream is not listening, so a
        // stopped stream still reporting one describes a listener that no longer exists — and it is the number
        // an operator would dial.
        Assert.Null(manager.Get(streamId)!.Descriptor.BoundPort);
    }

    [Fact]
    public async Task AStopThatLandsWhileTheStreamIsStillBindingStillReleasesTheEndpoint()
    {
        // Ownership begins when the socket does, not when the bind succeeds. A stop landing inside that await
        // finds an instance already holding the endpoint; handing it over afterwards would leave this window
        // releasing nothing, and a bound socket with no reference to it.
        TaskCompletionSource<int> stillBinding = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ITransportEndpoint listener = ListenerBinding(stillBinding.Task);
        (StreamManager manager, string streamId) = Seeded(Listening(), _ => listener);
        await using StreamManager owned = manager;

        // Not awaited: StartAsync runs as far as the bind it cannot complete, so this is parked in the window.
        Task starting = manager.StartAsync(streamId);
        await manager.StopAsync(streamId);

        await listener.Received(1).DisposeAsync();
        Assert.NotEqual(StreamStatus.Listening, manager.Get(streamId)!.Status);
        await starting.WaitAsync(TimeSpan.FromSeconds(10));
    }

    /// <summary>
    /// A stop that lands before the bind ends the start, and ends it quietly.
    /// </summary>
    /// <remarks>
    /// Both halves of one claim, because one await pins them: the wait returns at all only if the stop's token
    /// reached it, and it returns without throwing only if the start absorbs the cancellation. Neither can be
    /// observed without the other — a start that never returns cannot be asked what it threw.
    /// <para>
    /// The endpoint is a substitute whose <c>DisposeAsync</c> does nothing, which is what makes this a test of
    /// the token rather than of the transport. A real endpoint's disposal cancels a pending bind by its own
    /// documented contract, so it would end this wait whatever the start passed in — and the Simulator would
    /// still be relying on somebody else's contract to answer its own caller. Arranging that on the double is
    /// not open to us anyway: <c>DisposeAsync</c> returns a <c>ValueTask</c>, the one shape NSubstitute cannot
    /// be given behaviour for without tripping CA2012, and this repository bans the suppression that would
    /// silence it.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task AStopThatLandsBeforeTheBindEndsTheStartQuietly()
    {
        TaskCompletionSource<int> neverBinds = new(TaskCreationOptions.RunContinuationsAsynchronously);
        (StreamManager manager, string streamId) = Seeded(Listening(), _ => ListenerBinding(neverBinds.Task));
        await using StreamManager owned = manager;

        // Deliberately not awaited. StartAsync runs synchronously as far as the bind it cannot complete, so the
        // task it hands back is already parked in exactly the window the stop has to land in — no sleeping, and
        // no dependence on how fast anything is.
        Task starting = manager.StartAsync(streamId);
        await manager.StopAsync(streamId);

        // The timeout is the first half of the assertion, not a deadlock guard: without the token in the wait
        // this sits out the full 30-second BindTimeout. The absence of a throw is the second half — the start
        // is the caller's task, so a cancellation escaping here is what POST /api/streams/{id}/start answers
        // with, which is a 500 for a stream that did exactly what was asked.
        await starting.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task AStopDuringAFirstBindReportsStopped()
    {
        // The sharper half of the case above, and the Simulator's version of the Receiver's `Idle` case: on
        // a first start the stream is still Scheduled, so a guard promoting only the three live states declines
        // to say a stop happened at all — leaving the operator's stop reported as the state before their start.
        TaskCompletionSource<int> neverBinds = new(TaskCreationOptions.RunContinuationsAsynchronously);
        (StreamManager manager, string streamId) = Seeded(Listening(), _ => ListenerBinding(neverBinds.Task));
        await using StreamManager owned = manager;
        Assert.Equal(StreamStatus.Scheduled, manager.Get(streamId)!.Status);

        Task starting = manager.StartAsync(streamId);
        await manager.StopAsync(streamId);
        await starting.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(StreamStatus.Stopped, manager.Get(streamId)!.Status);
    }

    [Fact]
    public async Task StoppingAStreamThatWasNeverStartedLeavesItScheduled()
    {
        // The other side of that guard: "a stop reports Stopped" is about a stream that was started, not about
        // any stream asked to stop. One that never ran holds no listener and has nothing to report stopping.
        (StreamManager manager, string streamId) = Seeded(Listening(), _ => BoundListener());
        await using StreamManager owned = manager;

        await manager.StopAsync(streamId);

        Assert.Equal(StreamStatus.Scheduled, manager.Get(streamId)!.Status);
    }

    /// <summary>
    /// A stop after the last message has gone leaves the stream <c>Complete</c>, not <c>Stopped</c>.
    /// </summary>
    /// <remarks>
    /// The limit of "a released listener reports the stop". A Server-role stream goes on holding its socket
    /// after its replay finishes — nothing gives the port back until the operator stops it — so the release
    /// fires on a stream whose run already has a verdict. <c>Complete</c> and <c>Stopped</c> are claims about
    /// *delivery* rather than about liveness: Complete says every message went, Stopped says the operator cut it
    /// short. Overwriting the first with the second reports a truncated replay that was not truncated, and the
    /// widened promotion is one clause away from doing exactly that.
    /// </remarks>
    [Fact]
    public async Task StoppingAStreamThatFinishedItsReplayLeavesItComplete()
    {
        InMemoryTransport listener = InMemoryTransport.Listener();
        (StreamManager manager, string streamId) = Seeded(Listening(), _ => listener, Acking());
        await using StreamManager owned = manager;
        await manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10));

        _ = await listener.ConnectAsync();
        await Wait.Until(() => manager.Get(streamId)!.Status == StreamStatus.Complete);

        await manager.StopAsync(streamId);

        Assert.Equal(StreamStatus.Complete, manager.Get(streamId)!.Status);
    }

    [Fact]
    public async Task ABindThatFailsIsStillReportedAsAnError()
    {
        // The guard against the fix overreaching. Treating a cancellation as "not a fault" must not swallow a
        // fault: a bind that cannot succeed faults ListeningPort by contract, and that is a genuine failure the
        // start still has to answer with — raised to the app *and* thrown to the caller, which is what lets
        // POST /api/streams/{id}/start report a port already in use rather than a silent no-op.
        TaskCompletionSource<int> bind = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bind.SetException(new InvalidOperationException("address already in use"));
        (StreamManager manager, string streamId) = Seeded(Listening(), _ => ListenerBinding(bind.Task));
        await using StreamManager owned = manager;

        List<Exception> reported = [];
        manager.StreamErrored += (_, ex) => reported.Add(ex);

        InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10)));

        Assert.Equal("address already in use", thrown.Message);
        Assert.Equal("address already in use", Assert.Single(reported).Message);
    }

    /// <summary>
    /// A bind that never reports a port is answered by the timeout, not waited on forever.
    /// </summary>
    /// <remarks>
    /// Two claims one test can make because the timeout is a constructor parameter. That the wait is
    /// <em>given</em> a timeout at all — drop the argument in a refactor and this hangs rather than fails, which
    /// nothing else here would notice. And that a timed-out bind is a fault rather than a cancellation: it is the
    /// one failure a reader might reasonably file under "the start was interrupted", and filing it there swallows
    /// the only answer an operator gets about a listener that never came up. It arrives named as
    /// <c>BindTimedOut</c> rather than as the framework's <see cref="TimeoutException"/>, whose text is English
    /// only, and the descriptor keeps that name for the row.
    /// <para>
    /// <see cref="TimeSpan.Zero"/> rather than a small delay, so there is no timing in the test at all — the
    /// bind is simply already out of time when it is awaited. The outer guard stays a deadlock guard, and
    /// nothing here asserts how long anything took.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task ABindThatOutlastsItsTimeoutIsReportedAsAnError()
    {
        TaskCompletionSource<int> neverBinds = new(TaskCreationOptions.RunContinuationsAsynchronously);
        (StreamManager manager, string streamId) = Seeded(
            Listening(), _ => ListenerBinding(neverBinds.Task), bindTimeout: TimeSpan.Zero);
        await using StreamManager owned = manager;

        List<Exception> reported = [];
        manager.StreamErrored += (_, ex) => reported.Add(ex);

        await Assert.ThrowsAsync<TransportFailureException>(
            () => manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10)));

        Assert.Equal("BindTimedOut", Assert.IsType<TransportFailureException>(Assert.Single(reported)).Kind);
        Assert.Equal("BindTimedOut", manager.Get(streamId)!.Descriptor.Failure?.Kind);
        Assert.NotEqual(StreamStatus.Listening, manager.Get(streamId)!.Status);
    }

    [Fact]
    public async Task AStoppedServerRoleStreamBindsAgainWhenItIsRestarted()
    {
        // Releasing on stop has to leave the stream startable rather than spent: the operator's next act after
        // stopping one is usually starting it again. A second endpoint is the evidence — the status alone would
        // read the same whether it rebound or resumed a socket it never let go of.
        List<ITransportEndpoint> bound = [];
        (StreamManager manager, string streamId) = Seeded(Listening(), _ =>
        {
            ITransportEndpoint endpoint = BoundListener();
            bound.Add(endpoint);
            return endpoint;
        });
        await using StreamManager owned = manager;

        await manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10));
        await manager.StopAsync(streamId);
        await manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(2, bound.Count);
        Assert.Equal(StreamStatus.Listening, manager.Get(streamId)!.Status);
    }

    #endregion
}
