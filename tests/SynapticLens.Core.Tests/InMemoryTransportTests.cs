using System.Text;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.TestSupport;

namespace SynapticLens.Core.Tests;

/// <summary>
/// The in-memory transport is a stand-in for the real ones, so it is held to their contract.
/// </summary>
/// <remarks>
/// A double that lies is worse than the socket it replaced: every test that trusts it inherits the lie, and
/// they all still pass. These assert the parts the migrated receiver tests actually lean on — bytes arriving
/// both ways, EOF on close, and the <c>ListeningPort</c> contract that differs by role.
/// </remarks>
public class InMemoryTransportTests
{
    #region Non-Public Data Members

    private static readonly TimeSpan Generous = TimeSpan.FromSeconds(10);

    #endregion

    #region Non-Public Properties/Methods

    private static async Task<string> ReadText(ITransportChannel ch, CancellationToken ct)
    {
        byte[] buffer = new byte[256];
        int n = await ch.ReceiveAsync(buffer, ct);
        return Encoding.ASCII.GetString(buffer, 0, n);
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task WhatOneEndSendsTheOtherReceives()
    {
        using CancellationTokenSource cts = new(Generous);
        (ITransportChannel first, ITransportChannel second) = DuplexChannel.Pair();

        await first.SendAsync(Encoding.ASCII.GetBytes("PING"), cts.Token);
        Assert.Equal("PING", await ReadText(second, cts.Token));

        // Both directions, because a receiver reads a message and writes an acknowledgement back down the same
        // channel — a pipe that only carried one way would pass a send test and hang every ACK test.
        await second.SendAsync(Encoding.ASCII.GetBytes("PONG"), cts.Token);
        Assert.Equal("PONG", await ReadText(first, cts.Token));
    }

    [Fact]
    public async Task ClosingOneEndReportsEndOfStreamToTheOther()
    {
        using CancellationTokenSource cts = new(Generous);
        (ITransportChannel first, ITransportChannel second) = DuplexChannel.Pair();

        await first.DisposeAsync();

        // 0 means "closed by the peer" for every real channel, and a codec's receive loop ends on it. Blocking
        // here instead would hang whatever awaited the loop rather than failing.
        byte[] buffer = new byte[16];
        Assert.Equal(0, await second.ReceiveAsync(buffer, cts.Token));
    }

    [Fact]
    public async Task QueuedBytesSurviveTheSenderClosing()
    {
        using CancellationTokenSource cts = new(Generous);
        (ITransportChannel first, ITransportChannel second) = DuplexChannel.Pair();

        await first.SendAsync(Encoding.ASCII.GetBytes("LAST"), cts.Token);
        await first.DisposeAsync();

        // A real socket delivers what was already written before the FIN. Dropping it would make a fast sender
        // look like a lost message.
        Assert.Equal("LAST", await ReadText(second, cts.Token));
        Assert.Equal(0, await second.ReceiveAsync(new byte[16], cts.Token));
    }

    [Fact]
    public async Task AListenerReportsAPortAndDeliversConnectionsToItsHandler()
    {
        using CancellationTokenSource cts = new(Generous);
        await using InMemoryTransport listener = InMemoryTransport.Listener();
        TaskCompletionSource<string> received = new();

        _ = listener.ListenAsync(async (ch, ct) =>
        {
            received.TrySetResult(await ReadText(ch, ct));
            await ch.SendAsync(Encoding.ASCII.GetBytes("ACK"), ct);
        }, cts.Token);

        Assert.NotEqual(0, await listener.ListeningPort.WaitAsync(cts.Token));

        ITransportChannel client = await listener.ConnectAsync();
        await client.SendAsync(Encoding.ASCII.GetBytes("HELLO"), cts.Token);

        Assert.Equal("HELLO", await received.Task.WaitAsync(cts.Token));
        Assert.Equal("ACK", await ReadText(client, cts.Token));
    }

    [Fact]
    public async Task ADiallerNeverReportsAListeningPort()
    {
        // The contract a real client keeps: it binds nothing, so there is no port and awaiting one hangs. A
        // receiver's StartAsync branches on exactly this, so a double that completed it would hide the branch.
        using CancellationTokenSource cts = new(TimeSpan.FromMilliseconds(200));
        await using InMemoryTransport dialler = InMemoryTransport.Dialler(new ScriptedChannel());

        Assert.Equal(TransportRole.Client, dialler.Role);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => dialler.ListeningPort.WaitAsync(cts.Token));
    }

    [Fact]
    public async Task ConnectingBeforeAnythingListensSaysSoRatherThanHanging()
    {
        await using InMemoryTransport listener = InMemoryTransport.Listener();

        // The real equivalent is connection-refused. An empty task or a hang would turn an ordering mistake in
        // a test into a timeout somewhere unrelated.
        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
            listener.ConnectAsync);
        Assert.Contains("listening", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    #endregion
}
