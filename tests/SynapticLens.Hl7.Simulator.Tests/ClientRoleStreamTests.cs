using NSubstitute;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Simulator.Models;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Simulator.Tests;

/// <summary>
/// What a Client-role stream does while it is dialling, and what a stop landing in that window reports.
/// </summary>
/// <remarks>
/// The Server-role counterpart is <see cref="ServerRoleStreamTests"/>, and these are the same claims one role
/// over: a start that answers, a stop that reaches the wait the start is parked on, and an endpoint somebody
/// owns. The window is wider here than it is for a bind — <c>TcpTransport.OpenAsync</c> retries a refused
/// connection over five backoff delays before giving up — which is why the dial is the half where an operator
/// notices.
/// <para>
/// The endpoint is a substitute whose <c>OpenAsync</c> ends only on its token, so a dial that is never
/// cancelled never completes. That is what makes these tests of the token: before it was passed, the same
/// arrangement sat out the whole retry sequence with the stop unable to touch it.
/// </para>
/// </remarks>
public class ClientRoleStreamTests
{
    #region Non-Public Data Members

    private const string Adt =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|M1|P|2.5\rEVN|A01|20240101120000\rPID|1||1\rPV1|1|I|WARD\r";

    #endregion

    #region Non-Public Properties/Methods

    private static TransportOptions Dialling()
        => new()
        {
            Protocol = Protocol.Tcp,
            Role = TransportRole.Client,
            Host = "127.0.0.1",
            Port = 9,
            Framing = Framing.Mllp,
        };

    /// <summary>
    /// A Client-role endpoint whose dial ends only when the token it was handed is cancelled.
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

    /// <summary>
    /// A Client-role endpoint that connects at once, handing back a channel nothing reads.
    /// </summary>
    private static ITransportEndpoint Connects()
    {
        ITransportEndpoint endpoint = Substitute.For<ITransportEndpoint>();
        endpoint.Role.Returns(TransportRole.Client);
        endpoint.OpenAsync(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult<ITransportChannel>(new ScriptedChannel()));
        return endpoint;
    }

    /// <summary>
    /// A Client-role endpoint whose dial fails outright, the way a refused connection does once its retries
    /// are spent.
    /// </summary>
    private static ITransportEndpoint Refuses(Exception failure)
    {
        ITransportEndpoint endpoint = Substitute.For<ITransportEndpoint>();
        endpoint.Role.Returns(TransportRole.Client);
        endpoint.OpenAsync(Arg.Any<CancellationToken>()).Returns<Task<ITransportChannel>>(_ => throw failure);
        return endpoint;
    }

    /// <summary>
    /// A codec that acknowledges at once, so a stream that does connect runs rather than waiting out an ACK
    /// timeout against a channel nothing answers on.
    /// </summary>
    private static IHl7Codec Acking()
    {
        IHl7Codec codec = Substitute.For<IHl7Codec>();
        codec.SendAsync(Arg.Any<ITransportChannel>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new SendResult(AckCode.AA, null)));
        return codec;
    }

    /// <summary>
    /// A manager holding one built, startable Client-role stream over the given endpoints.
    /// </summary>
    private static (StreamManager Manager, string StreamId) Seeded(Func<TransportOptions, ITransportEndpoint> endpoints)
    {
        StreamManager manager = new(endpoints, _ => Acking());
        StreamTemplate template = manager.RegisterTemplate("t", new Hl7Parser().ParseFile(Adt), []);
        StreamInstance inst = manager.CreateInstance(Guid.NewGuid(), template.TemplateId, "s", []);
        // >= the 200ms worker threshold, so this stays on the in-process path that dials here.
        manager.BuildSchedule(inst.StreamId, new ReplayOptions { Mode = TimingMode.FixedRate, FixedRateHz = 1, LoopCount = 1 });
        manager.SetTransport(inst.StreamId, Dialling());
        return (manager, inst.StreamId);
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// A stop that lands during the dial ends the start, and ends it quietly.
    /// </summary>
    /// <remarks>
    /// Both halves on one await, for the reason the Server-role file gives: the wait returns at all only if the
    /// stop's token reached <c>OpenAsync</c>, and it returns without throwing only if the start absorbs the
    /// cancellation. A start that never returns cannot be asked what it threw.
    /// </remarks>
    [Fact]
    public async Task AStopThatLandsDuringTheDialEndsTheStartQuietly()
    {
        (StreamManager manager, string streamId) = Seeded(_ => NeverConnects());
        await using StreamManager owned = manager;

        // Not awaited: StartAsync runs synchronously as far as the dial it cannot complete, so the task it
        // hands back is already parked in the window the stop has to land in.
        Task starting = manager.StartAsync(streamId);
        await manager.StopAsync(streamId);

        await starting.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task AStopDuringTheDialReportsStopped()
    {
        // The stream is still Scheduled when the stop lands — it never reached Running, because there is no
        // channel to run over — so holding the endpoint is the only thing that says a start happened. The
        // Receiver reports Stopped for the same case and by the same rule.
        (StreamManager manager, string streamId) = Seeded(_ => NeverConnects());
        await using StreamManager owned = manager;
        Assert.Equal(StreamStatus.Scheduled, manager.Get(streamId)!.Status);

        Task starting = manager.StartAsync(streamId);
        await manager.StopAsync(streamId);
        await starting.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(StreamStatus.Stopped, manager.Get(streamId)!.Status);
    }

    [Fact]
    public async Task StoppingADiallingStreamReleasesTheEndpointItOpened()
    {
        // The half without which the status above would be a lie. The endpoint was a local of the method that
        // created it, so nothing disposed it however the dial turned out.
        ITransportEndpoint endpoint = NeverConnects();
        (StreamManager manager, string streamId) = Seeded(_ => endpoint);
        await using StreamManager owned = manager;

        Task starting = manager.StartAsync(streamId);
        await manager.StopAsync(streamId);
        await starting.WaitAsync(TimeSpan.FromSeconds(10));

        await endpoint.Received(1).DisposeAsync();
    }

    [Fact]
    public async Task StoppingAConnectedStreamReleasesTheEndpointItDialled()
    {
        // Ownership has to outlast the dial, not end with it: the endpoint stays held for as long as the stream
        // is the thing an operator stops, exactly as the Server-role listener does.
        ITransportEndpoint endpoint = Connects();
        (StreamManager manager, string streamId) = Seeded(_ => endpoint);
        await using StreamManager owned = manager;
        await manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10));

        await manager.StopAsync(streamId);

        await endpoint.Received(1).DisposeAsync();
    }

    [Fact]
    public async Task ASecondStartWhileTheFirstIsDiallingReleasesTheFirstEndpoint()
    {
        // Taking ownership means something has to happen to what is already owned. A dialling stream is still
        // Scheduled, so the status guard on Start does not see it and a second start reaches the dial — which
        // without this would overwrite the first endpoint and leave it held by nothing. Releasing what it
        // replaces is what StartAsync already does for a runnable it supersedes.
        List<ITransportEndpoint> opened = [];
        (StreamManager manager, string streamId) = Seeded(_ =>
        {
            ITransportEndpoint endpoint = NeverConnects();
            opened.Add(endpoint);
            return endpoint;
        });
        await using StreamManager owned = manager;

        Task first = manager.StartAsync(streamId);
        Task second = manager.StartAsync(streamId);

        // Wait for the hand-over before stopping, rather than firing all three at once. Not a timing fudge:
        // the instance serializes taking and giving up an endpoint, so a stop issued now queues behind the
        // second start's hand-over instead of interleaving with it — and a stop that lands *first* would
        // legitimately leave the second start owning an endpoint the stop never saw, which is a different
        // claim from the one this test makes.
        await Wait.Until(() => opened.Count == 2 && opened[0].ReceivedCalls().Any(c => c.GetMethodInfo().Name == nameof(IAsyncDisposable.DisposeAsync)));
        await manager.StopAsync(streamId);
        await first.WaitAsync(TimeSpan.FromSeconds(10));
        await second.WaitAsync(TimeSpan.FromSeconds(10));

        await opened[0].Received(1).DisposeAsync();
        await opened[1].Received(1).DisposeAsync();
    }

    [Fact]
    public async Task ADialThatFailsIsStillReportedAsAnError()
    {
        // The guard against the fix overreaching. Treating a cancellation as "not a fault" must not swallow a
        // fault: a refused connection is what the operator most needs the start to answer with, and it reaches
        // them twice over — raised to the app, and thrown to the caller so POST .../start says why.
        (StreamManager manager, string streamId) = Seeded(_ => Refuses(new IOException("connection refused")));
        await using StreamManager owned = manager;

        List<Exception> reported = [];
        manager.StreamErrored += (_, ex) => reported.Add(ex);

        IOException thrown = await Assert.ThrowsAsync<IOException>(
            () => manager.StartAsync(streamId).WaitAsync(TimeSpan.FromSeconds(10)));

        Assert.Equal("connection refused", thrown.Message);
        Assert.Equal("connection refused", Assert.Single(reported).Message);
    }

    #endregion
}
