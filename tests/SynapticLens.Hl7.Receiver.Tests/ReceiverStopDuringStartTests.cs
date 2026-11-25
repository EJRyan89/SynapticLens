using NSubstitute;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Receiver.Models;

namespace SynapticLens.Hl7.Receiver.Tests;

/// <summary>
/// What a receiver reports when a stop — or a second start — overlaps a start that has not finished binding.
/// </summary>
/// <remarks>
/// Neither of the other two receiver files can hold these. <see cref="ReceiverBindingTests"/> binds real
/// sockets, which bind too fast to stop in the middle of; <see cref="ReceiverTests"/> runs on
/// <c>InMemoryTransport</c>, whose <c>ListenAsync</c> publishes its port synchronously for the same reason. The
/// window under test is "bound has not happened yet", so the endpoint here is a substitute whose
/// <see cref="ITransportEndpoint.ListeningPort"/> completes only when the test says so.
/// <para>
/// The defect these pin: a stop cancels the token the start is waiting on, so a start that treats its own
/// cancellation as a failure reports <see cref="ReceiverStatus.Error"/> with the cancellation's message, racing the
/// stop's own <see cref="ReceiverStatus.Stopped"/> — the same user action reported differently run to run. A
/// second start is the same overlap with the endpoint as the contested field: two starts that both found no
/// endpoint each built one, and the first was overwritten and never disposed.
/// </para>
/// <para>
/// The overlaps are reached from inside the receiver's own calls — the transport factory, a token's cancellation —
/// rather than from a second thread, so each lands at one fixed point every run instead of wherever a scheduler
/// happens to put it.
/// </para>
/// </remarks>
public class ReceiverStopDuringStartTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    private static ReceiverOptions Listening()
        => new()
        {
            Transport = new TransportOptions
            {
                Protocol = Protocol.Tcp,
                Role = TransportRole.Server,
                Port = 0,
                Framing = Framing.Mllp,
            },
        };

    private static ReceiverOptions Dialling()
        => new()
        {
            Transport = new TransportOptions
            {
                Protocol = Protocol.Tcp,
                Role = TransportRole.Client,
                Host = "127.0.0.1",
                Port = 9,
                Framing = Framing.Mllp,
            },
        };

    /// <summary>
    /// A Server-role endpoint that is listening but has not published a port: its
    /// <see cref="ITransportEndpoint.ListeningPort"/> completes only when <paramref name="bind"/> does.
    /// </summary>
    /// <remarks>
    /// <c>ListenAsync</c> answers with a task that ends on cancellation, which is the shape every real
    /// transport's has — the receiver's listen loop awaits it, so a substitute returning a completed task would
    /// unwind that loop immediately and take the test off the path it is about.
    /// </remarks>
    private static ITransportEndpoint HeldBind(TaskCompletionSource<int> bind)
    {
        ITransportEndpoint endpoint = Substitute.For<ITransportEndpoint>();
        endpoint.Role.Returns(TransportRole.Server);
        endpoint.ListeningPort.Returns(bind.Task);
        endpoint
            .ListenAsync(Arg.Any<Func<ITransportChannel, CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(ci => Task.Delay(Timeout.Infinite, ci.Arg<CancellationToken>()));
        return endpoint;
    }

    /// <summary>
    /// A transport factory handing out <paramref name="endpoints"/> in order, and how many it has handed out.
    /// </summary>
    /// <remarks>
    /// The count is the sharp assertion for a second start: the status reads the same whether it did nothing or
    /// quietly built an endpoint of its own.
    /// </remarks>
    private static (Func<TransportOptions, ITransportEndpoint> Factory, Func<int> Built) InOrder(
        params ITransportEndpoint[] endpoints)
    {
        int built = 0;
        return (_ => endpoints[built++], () => built);
    }

    /// <summary>
    /// A Server-role endpoint whose bind has already failed, so a start leaves the receiver in Error.
    /// </summary>
    private static ITransportEndpoint FailedBind()
    {
        TaskCompletionSource<int> bind = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bind.SetException(new InvalidOperationException("address already in use"));
        return HeldBind(bind);
    }

    /// <summary>
    /// A Client-role endpoint whose dial never completes.
    /// </summary>
    private static ITransportEndpoint NeverConnects()
    {
        ITransportEndpoint endpoint = Substitute.For<ITransportEndpoint>();
        endpoint.Role.Returns(TransportRole.Client);
        endpoint
            .OpenAsync(Arg.Any<CancellationToken>())
            .Returns(ci => Task.Delay(Timeout.Infinite, ci.Arg<CancellationToken>())
                .ContinueWith<ITransportChannel>(static _ => throw new OperationCanceledException(), TaskScheduler.Default));
        return endpoint;
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task AStopThatLandsBeforeTheBindReportsStoppedRatherThanError()
    {
        TaskCompletionSource<int> neverBinds = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using ReceiverEndpoint receiver = new("r1", Guid.NewGuid(), Listening(), _ => HeldBind(neverBinds));

        // Deliberately not awaited. StartAsync runs synchronously as far as the bind it cannot complete, so the
        // task it hands back is already parked in exactly the window the stop has to land in — no sleeping, and
        // no dependence on how fast anything is.
        Task starting = receiver.StartAsync();
        await receiver.StopAsync();

        // The start must also unwind quietly: it is the caller's task, so a cancellation escaping here would
        // surface as a failed POST rather than as a stopped receiver.
        await starting;

        Assert.Equal(ReceiverStatus.Stopped, receiver.Status);
        Assert.Null(receiver.Failure);
    }

    [Fact]
    public async Task AStopDuringAFirstStartDoesNotLeaveTheReceiverIdle()
    {
        // The sharper half of the case above, which settles on Error every time rather than half the time if it
        // regresses: on a *first* start the receiver is still Idle, so a stop guarded on the status declines to
        // write Stopped and the cancelled start's Error stands unopposed.
        TaskCompletionSource<int> neverBinds = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using ReceiverEndpoint receiver = new("r1", Guid.NewGuid(), Listening(), _ => HeldBind(neverBinds));
        Assert.Equal(ReceiverStatus.Idle, receiver.Status);

        Task starting = receiver.StartAsync();
        await receiver.StopAsync();
        await starting;

        Assert.Equal(ReceiverStatus.Stopped, receiver.Status);
    }

    [Fact]
    public async Task AStopThatLandsAsTheBindCompletesStillReportsStopped()
    {
        // The residual window, and the reason the fix is more than a filtered catch: with the bind already
        // complete, the start is on its way to writing Listening while the stop writes Stopped. Completing the
        // bind and stopping without awaiting in between leaves the start's continuation on the thread pool for
        // the scheduler to interleave, so this drives whichever order it picks — and *both* must settle on
        // Stopped, because the user asked for a stop and got one.
        TaskCompletionSource<int> bind = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using ReceiverEndpoint receiver = new("r1", Guid.NewGuid(), Listening(), _ => HeldBind(bind));

        Task starting = receiver.StartAsync();
        bind.SetResult(51000);
        await receiver.StopAsync();
        await starting;

        Assert.Equal(ReceiverStatus.Stopped, receiver.Status);
    }

    [Fact]
    public async Task AClientRoleReceiverStoppedBeforeItConnectsReportsStopped()
    {
        // A dialling receiver publishes nothing until the peer answers, so it too is Idle when the stop lands.
        // It reports Stopped for the same reason the listening one does: a start happened, and it was stopped.
        await using ReceiverEndpoint receiver = new("r1", Guid.NewGuid(), Dialling(), _ => NeverConnects());

        await receiver.StartAsync();
        await receiver.StopAsync();

        Assert.Equal(ReceiverStatus.Stopped, receiver.Status);
    }

    [Fact]
    public async Task StoppingAReceiverThatNeverStartedLeavesItIdle()
    {
        // The other side of the same guard: "a stop reports Stopped" is about a receiver that was started, not
        // about any receiver that is asked to stop. One that never ran has nothing to report having stopped.
        await using ReceiverEndpoint receiver = new(
            "r1", Guid.NewGuid(), Listening(), _ => HeldBind(new TaskCompletionSource<int>()));

        await receiver.StopAsync();

        Assert.Equal(ReceiverStatus.Idle, receiver.Status);
    }

    [Fact]
    public async Task ABindThatFailsIsStillReportedAsAnError()
    {
        // The guard against the fix overreaching. Treating a cancellation as "not a fault" must not swallow a
        // fault: a bind that cannot succeed faults ListeningPort by contract, and that is a genuine Error the
        // start still has to answer with.
        TaskCompletionSource<int> bind = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bind.SetException(new InvalidOperationException("address already in use"));
        await using ReceiverEndpoint receiver = new("r1", Guid.NewGuid(), Listening(), _ => HeldBind(bind));

        await receiver.StartAsync();

        Assert.Equal(ReceiverStatus.Error, receiver.Status);
        Assert.Equal("address already in use", receiver.Failure?.Detail);
        Assert.Null(receiver.Failure?.Kind);
    }

    /// <summary>
    /// A bind that never reports a port is answered by the timeout, not waited on forever.
    /// </summary>
    /// <remarks>
    /// The Simulator's <c>ABindThatOutlastsItsTimeoutIsReportedAsAnError</c> is the same claim on the other side
    /// of the pair, and the two are worth keeping in step because the mistake they guard is one edit that would
    /// look right on either: a timed-out bind is the one failure a reader might file under "the start was
    /// interrupted", and the filter above it absorbs interruptions. Filing it there swallows the only answer an
    /// operator gets about a listener that never came up. It also pins that the wait is <em>given</em> a timeout
    /// at all — without one this hangs rather than fails.
    /// <para>
    /// The exception does not survive to be type-checked here, because the start records it on
    /// <see cref="ReceiverEndpoint.Failure"/> and returns. Its kind is what pins it to <em>this</em> failure, and
    /// is the thing the row needs: the framework's own timeout text is English only.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task ABindThatOutlastsItsTimeoutIsReportedAsAnError()
    {
        TaskCompletionSource<int> neverBinds = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using ReceiverEndpoint receiver = new(
            "r1", Guid.NewGuid(), Listening(), _ => HeldBind(neverBinds), bindTimeout: TimeSpan.Zero);

        // TimeSpan.Zero leaves no timing in the test: the bind is already out of time when it is awaited. The
        // guard is a deadlock guard, and nothing here asserts how long anything took.
        await receiver.StartAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(ReceiverStatus.Error, receiver.Status);
        Assert.Equal("BindTimedOut", receiver.Failure?.Kind);
        Assert.Equal(new Dictionary<string, string> { ["seconds"] = "0" }, receiver.Failure?.Params);
    }

    /// <summary>
    /// A second start landing while the first is still building its endpoint does nothing, and leaks nothing.
    /// </summary>
    /// <remarks>
    /// The defect this pins: the start tested the endpoint and assigned it with nothing ordering the two, so two
    /// starts could both find none, both build one, and the second assignment overwrote the first — an endpoint
    /// nothing pointed at, never disposed. The second start is made from inside the factory building the first's
    /// endpoint, which is the widest point between that test and that assignment, so a claim taken any later than
    /// the test lets it through. Real threads are kept out by the lock; what this pins is that the claim is
    /// already taken when they are let in.
    /// </remarks>
    [Fact]
    public async Task ASecondStartLandingWhileTheFirstBuildsItsEndpointDoesNothing()
    {
        TaskCompletionSource<int> bind = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ITransportEndpoint endpoint = HeldBind(bind);
        ReceiverEndpoint? self = null;
        Task? second = null;
        int built = 0;
        await using ReceiverEndpoint receiver = new("r1", Guid.NewGuid(), Listening(), _ =>
        {
            if (++built == 1)
            {
                second = self!.StartAsync();
            }

            return endpoint;
        });
        self = receiver;

        Task first = receiver.StartAsync();
        await second!;
        bind.SetResult(51000);
        await first;

        Assert.Equal(1, built);
        Assert.Equal(ReceiverStatus.Listening, receiver.Status);
        Assert.Equal(51000, receiver.Descriptor.Port);
    }

    /// <summary>
    /// A second start from Error, landing while the first is still waiting for its bind, does nothing.
    /// </summary>
    /// <remarks>
    /// The status cannot tell these two starts apart: it reads Error until the first one's bind answers, so a
    /// start deciding from the status took the first one's brand-new run for the failed one and replaced it. The
    /// started flag is what says a start is already coming up, and the failed run's endpoint is still given back.
    /// </remarks>
    [Fact]
    public async Task ASecondStartFromErrorWhileTheFirstAwaitsItsBindDoesNothing()
    {
        ITransportEndpoint failed = FailedBind();
        TaskCompletionSource<int> bind = new(TaskCreationOptions.RunContinuationsAsynchronously);
        (Func<TransportOptions, ITransportEndpoint> factory, Func<int> built) = InOrder(failed, HeldBind(bind));
        await using ReceiverEndpoint receiver = new("r1", Guid.NewGuid(), Listening(), factory);
        await receiver.StartAsync();
        Assert.Equal(ReceiverStatus.Error, receiver.Status);

        Task first = receiver.StartAsync();
        await receiver.StartAsync();
        bind.SetResult(51000);
        await first;

        Assert.Equal(2, built());
        Assert.Equal(ReceiverStatus.Listening, receiver.Status);
        await failed.Received(1).DisposeAsync();
    }

    /// <summary>
    /// A start whose connection cannot be built gives its claim back, so the next start is not a no-op.
    /// </summary>
    /// <remarks>
    /// The claim is taken before the endpoint is built, so a factory that throws would otherwise leave the receiver
    /// owned by a start that is no longer coming — Idle, and deaf to every start after it.
    /// </remarks>
    [Fact]
    public async Task AStartWhoseConnectionCannotBeBuiltLeavesTheReceiverStartable()
    {
        TaskCompletionSource<int> bound = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bound.SetResult(51000);
        int attempts = 0;
        await using ReceiverEndpoint receiver = new("r1", Guid.NewGuid(), Listening(), _ =>
            ++attempts == 1 ? throw new InvalidOperationException("no such certificate") : HeldBind(bound));

        await Assert.ThrowsAsync<InvalidOperationException>(() => receiver.StartAsync());
        await receiver.StartAsync();

        Assert.Equal(ReceiverStatus.Listening, receiver.Status);
    }

    /// <summary>
    /// A start landing while a failed receiver is being stopped keeps the run it started.
    /// </summary>
    /// <remarks>
    /// A failed run no longer holds the receiver, so a start may land while a stop is still giving that run back.
    /// The stop then has nothing left to report: the start's run is published and owns the status, and writing
    /// Stopped over it would leave a listening receiver reading Stopped — with its claim given up, so the next
    /// start would open a second listener beside it. The start is made from the failed run's cancellation, which
    /// the stop raises before it gives the endpoint back and waits for, so it lands inside the stop every run.
    /// </remarks>
    [Fact]
    public async Task AStartLandingWhileAFailedReceiverIsStoppedKeepsItsRun()
    {
        ReceiverEndpoint? self = null;
        Task? started = null;
        ITransportEndpoint failed = FailedBind();
        failed
            .ListenAsync(Arg.Any<Func<ITransportChannel, CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                CancellationToken run = ci.Arg<CancellationToken>();
                run.Register(() => started = self!.StartAsync());
                return Task.Delay(Timeout.Infinite, run);
            });
        TaskCompletionSource<int> bound = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bound.SetResult(51000);
        (Func<TransportOptions, ITransportEndpoint> factory, Func<int> built) =
            InOrder(failed, HeldBind(bound), HeldBind(bound));
        await using ReceiverEndpoint receiver = new("r1", Guid.NewGuid(), Listening(), factory);
        self = receiver;
        await receiver.StartAsync();
        Assert.Equal(ReceiverStatus.Error, receiver.Status);

        await receiver.StopAsync();
        await started!;

        Assert.Equal(ReceiverStatus.Listening, receiver.Status);

        // Still claimed: a further start finds the receiver live and opens nothing.
        await receiver.StartAsync();
        Assert.Equal(2, built());
    }

    #endregion
}
