using NSubstitute;
using SynapticLens.Core.Failures;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Core.Refusals;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Receiver.Models;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Receiver.Tests;

/// <summary>
/// The Receiver's transition table, one theory per action across every status a receiver can be in.
/// </summary>
/// <remarks>
/// <para>
/// The Simulator's half is <c>StreamTransitionTests</c>, and the table both follow is written down in
/// <c>design.md</c>: an action whose end state already holds is a no-op, and one that needs a different state is
/// refused with a kind and the status that blocked it. Where the rows differ — a receiver has no pause and no
/// schedule — it is because the action is direction-specific, not because one side was missed.
/// </para>
/// <para>
/// The endpoints are substitutes, so every status is reached without a socket: a listener whose bind completes
/// at once, a dial that connects at once, and a bind that fails.
/// </para>
/// </remarks>
public class ReceiverTransitionTests
{
    #region Non-Public Data Members

    private static readonly TransportOptions Listen =
        new() { Protocol = Protocol.Tcp, Role = TransportRole.Server, Port = 0, Framing = Framing.Mllp };

    private static readonly TransportOptions Dial =
        new() { Protocol = Protocol.Tcp, Role = TransportRole.Client, Host = "127.0.0.1", Port = 2575, Framing = Framing.Mllp };

    private static readonly TransportOptions Elsewhere =
        new() { Protocol = Protocol.Tcp, Role = TransportRole.Server, Port = 6000, Framing = Framing.Mllp };

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The transport a receiver is given: a listener that binds, a dial that connects, or — while
    /// <see cref="FailBinds"/> is set — a listener whose bind fails. Counts what it builds, so a start that opened
    /// nothing can be told from one that opened a second endpoint.
    /// </summary>
    private sealed class Transports
    {
        internal bool FailBinds { get; set; }

        internal int Built { get; private set; }

        internal ITransportEndpoint Create(TransportOptions options)
        {
            Built++;
            ITransportEndpoint endpoint = Substitute.For<ITransportEndpoint>();
            endpoint.Role.Returns(options.Role);
            endpoint
                .ListenAsync(Arg.Any<Func<ITransportChannel, CancellationToken, Task>>(), Arg.Any<CancellationToken>())
                .Returns(ci => Task.Delay(Timeout.Infinite, ci.Arg<CancellationToken>()));
            endpoint.ListeningPort.Returns(FailBinds
                ? Task.FromException<int>(new IOException("address in use"))
                : Task.FromResult(4000));
            endpoint.OpenAsync(Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromResult<ITransportChannel>(new ScriptedChannel()));
            return endpoint;
        }
    }

    /// <summary>
    /// A codec whose receive loop runs until its run is cancelled, as a connected peer's does.
    /// </summary>
    private static IHl7Codec Codec()
    {
        IHl7Codec codec = Substitute.For<IHl7Codec>();
        codec
            .ReceiveLoopAsync(
                Arg.Any<ITransportChannel>(), Arg.Any<Func<byte[], CancellationToken, Task<byte[]?>>>(),
                Arg.Any<CancellationToken>())
            .Returns(ci => Task.Delay(Timeout.Infinite, ci.ArgAt<CancellationToken>(2)));
        return codec;
    }

    /// <summary>
    /// A receiver put into <paramref name="status"/> the way it reaches it in use. Connected is a Client-role
    /// receiver, because only a dial connects; every other status is a listener's.
    /// </summary>
    private static async Task<(ReceiverEndpoint Receiver, Transports Transports)> InStatusAsync(ReceiverStatus status)
    {
        Transports transports = new();
        ReceiverOptions options = new() { Transport = status is ReceiverStatus.Connected ? Dial : Listen };
        ReceiverEndpoint receiver = new("r1", Guid.NewGuid(), options, transports.Create, _ => Codec());
        switch (status)
        {
            case ReceiverStatus.Listening:
            case ReceiverStatus.Connected:
                await receiver.StartAsync();
                break;
            case ReceiverStatus.Stopped:
                await receiver.StartAsync();
                await receiver.StopAsync();
                break;
            case ReceiverStatus.Error:
                transports.FailBinds = true;
                await receiver.StartAsync();
                transports.FailBinds = false;
                break;
        }

        await Wait.Until(() => receiver.Status == status);
        return (receiver, transports);
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Theory]
    [InlineData(ReceiverStatus.Idle, false)]
    [InlineData(ReceiverStatus.Listening, true)]
    [InlineData(ReceiverStatus.Connected, true)]
    [InlineData(ReceiverStatus.Stopped, false)]
    [InlineData(ReceiverStatus.Error, false)]
    public async Task ChangingTheConnectionIsRefusedOnlyWhileLive(ReceiverStatus from, bool refused)
    {
        (ReceiverEndpoint receiver, _) = await InStatusAsync(from);
        await using ReceiverEndpoint owned = receiver;
        TransportOptions before = receiver.Descriptor.Transport;

        if (refused)
        {
            InvalidStateRefusal refusal = Assert.Throws<InvalidStateRefusal>(() => receiver.Reconfigure(Elsewhere));
            Assert.Equal("ReceiverNotStopped", refusal.Kind);
            Assert.Equal(from.ToString(), refusal.Parameters["status"]);
            // The run goes on over the socket it opened, and the descriptor goes on saying so.
            Assert.Equal(before, receiver.Descriptor.Transport);
        }
        else
        {
            // Error takes it too: changing the connection is how a bad port is put right.
            receiver.Reconfigure(Elsewhere);
            Assert.Equal(Elsewhere, receiver.Descriptor.Transport);
        }

        Assert.Equal(from, receiver.Status);
    }

    [Theory]
    [InlineData(ReceiverStatus.Idle, ReceiverStatus.Listening, true)]
    [InlineData(ReceiverStatus.Listening, ReceiverStatus.Listening, false)]
    [InlineData(ReceiverStatus.Connected, ReceiverStatus.Connected, false)]
    [InlineData(ReceiverStatus.Stopped, ReceiverStatus.Listening, true)]
    [InlineData(ReceiverStatus.Error, ReceiverStatus.Listening, true)]
    public async Task StartingRunsAReceiverAtRestAndLeavesALiveOneAlone(
        ReceiverStatus from, ReceiverStatus to, bool opensAnEndpoint)
    {
        (ReceiverEndpoint receiver, Transports transports) = await InStatusAsync(from);
        await using ReceiverEndpoint owned = receiver;
        int built = transports.Built;

        await receiver.StartAsync();

        Assert.Equal(to, receiver.Status);
        Assert.Equal(opensAnEndpoint ? built + 1 : built, transports.Built);
        if (from is ReceiverStatus.Error)
        {
            // Started from its error rather than left reporting it; the reason went with the run that failed.
            Assert.Null(receiver.Failure);
        }
    }

    [Theory]
    [InlineData(ReceiverStatus.Idle, ReceiverStatus.Idle)]
    [InlineData(ReceiverStatus.Listening, ReceiverStatus.Stopped)]
    [InlineData(ReceiverStatus.Connected, ReceiverStatus.Stopped)]
    [InlineData(ReceiverStatus.Stopped, ReceiverStatus.Stopped)]
    [InlineData(ReceiverStatus.Error, ReceiverStatus.Stopped)]
    public async Task StoppingSettlesAStartedReceiverAndLeavesANeverStartedOneIdle(ReceiverStatus from, ReceiverStatus to)
    {
        (ReceiverEndpoint receiver, _) = await InStatusAsync(from);
        await using ReceiverEndpoint owned = receiver;

        await receiver.StopAsync();

        Assert.Equal(to, receiver.Status);
    }

    [Fact]
    public async Task AClientRoleReceiverWhosePeerClosesSettlesToErrorByNameAndStartsAgain()
    {
        // Every codec's receive loop returns normally when the peer closes — MLLP and raw on a zero-byte read —
        // so the first loop returning is the peer going away, and the second is a peer that stays.
        int loops = 0;
        IHl7Codec codec = Substitute.For<IHl7Codec>();
        codec
            .ReceiveLoopAsync(
                Arg.Any<ITransportChannel>(), Arg.Any<Func<byte[], CancellationToken, Task<byte[]?>>>(),
                Arg.Any<CancellationToken>())
            .Returns(ci => Interlocked.Increment(ref loops) == 1
                ? Task.CompletedTask
                : Task.Delay(Timeout.Infinite, ci.ArgAt<CancellationToken>(2)));
        Transports transports = new();
        await using ReceiverEndpoint receiver = new(
            "r1", Guid.NewGuid(), new ReceiverOptions { Transport = Dial }, transports.Create, _ => codec);

        await receiver.StartAsync();
        await Wait.Until(() => receiver.Status == ReceiverStatus.Error);

        Assert.False(receiver.IsLive);
        FailureReason failure = Assert.IsType<FailureReason>(receiver.Failure);
        Assert.Equal("PeerClosed", failure.Kind);
        Assert.Equal(new Dictionary<string, string> { ["remote"] = "in-memory" }, failure.Params);

        // The failed run gave up its claim, so a start dials afresh rather than finding the receiver still owned.
        await receiver.StartAsync();
        await Wait.Until(() => receiver.Status == ReceiverStatus.Connected);

        Assert.Equal(2, transports.Built);
        Assert.Null(receiver.Failure);
    }

    [Fact]
    public async Task AReceiveLoopEndedByAStopSettlesToStoppedNotToAPeerClose()
    {
        // A stop disposes the socket, and a codec reading it may then return normally rather than throw — the same
        // return a peer close makes. The stop is the newer fact, so it must not read as the peer going away.
        IHl7Codec codec = Substitute.For<IHl7Codec>();
        codec
            .ReceiveLoopAsync(
                Arg.Any<ITransportChannel>(), Arg.Any<Func<byte[], CancellationToken, Task<byte[]?>>>(),
                Arg.Any<CancellationToken>())
            .Returns(ci => Task.Delay(Timeout.Infinite, ci.ArgAt<CancellationToken>(2))
                .ContinueWith(static _ => { }, TaskScheduler.Default));
        await using ReceiverEndpoint receiver = new(
            "r1", Guid.NewGuid(), new ReceiverOptions { Transport = Dial }, new Transports().Create, _ => codec);
        await receiver.StartAsync();
        await Wait.Until(() => receiver.Status == ReceiverStatus.Connected);

        await receiver.StopAsync();

        Assert.Equal(ReceiverStatus.Stopped, receiver.Status);
        Assert.Null(receiver.Failure);
    }

    [Fact]
    public async Task StartAllStartsEveryReceiverThatIsNotLiveIncludingOneInError()
    {
        Transports transports = new();
        await using ReceiverManager manager = new(transports.Create, _ => Codec());
        Guid workspace = Guid.NewGuid();

        transports.FailBinds = true;
        ReceiverDescriptor failed = await manager.StartAsync(workspace, new ReceiverOptions { Transport = Listen });
        transports.FailBinds = false;
        ReceiverDescriptor stopped = await manager.StartAsync(workspace, new ReceiverOptions { Transport = Listen });
        await manager.StopAsync(stopped.ReceiverId);
        ReceiverDescriptor live = await manager.StartAsync(workspace, new ReceiverOptions { Transport = Listen });
        Assert.Equal(ReceiverStatus.Error, failed.Status);
        int built = transports.Built;

        await manager.StartAllAsync(workspace);

        Assert.All(manager.ListByWorkspace(workspace), r => Assert.Equal(ReceiverStatus.Listening, r.Status));
        // Two restarted; the one already listening was left alone rather than bound a second time.
        Assert.Equal(built + 2, transports.Built);
        Assert.Equal(ReceiverStatus.Listening, manager.Get(live.ReceiverId)!.Status);
    }

    [Fact]
    public async Task AnActionThatMustFindItsReceiverRefusesAnUnknownOne()
    {
        await using ReceiverManager manager = new(new Transports().Create, _ => Codec());

        NotFoundRefusal start = await Assert.ThrowsAsync<NotFoundRefusal>(() => manager.StartAsync("nope"));
        NotFoundRefusal reconfigure = Assert.Throws<NotFoundRefusal>(() => manager.Reconfigure("nope", Elsewhere));

        Assert.Equal("UnknownReceiver", start.Kind);
        Assert.Equal("UnknownReceiver", reconfigure.Kind);
        Assert.Equal("nope", start.Parameters["id"]);
    }

    [Fact]
    public async Task StoppingOrRemovingAnUnknownReceiverIsANoOp()
    {
        await using ReceiverManager manager = new(new Transports().Create, _ => Codec());

        await manager.StopAsync("nope");
        await manager.RemoveAsync("nope");

        Assert.Empty(manager.ListByWorkspace(Guid.Empty));
    }

    #endregion
}
