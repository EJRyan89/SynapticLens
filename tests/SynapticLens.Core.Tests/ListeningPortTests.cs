using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.TestSupport;

namespace SynapticLens.Core.Tests;

/// <summary>
/// <see cref="ITransportEndpoint.ListeningPort"/> — where a listener bound, and that it is ready.
/// </summary>
/// <remarks>
/// Both halves exist to remove a dependency on luck. Asking the operating system to assign the port at the real
/// bind is the only way to take one without racing whoever takes the next; awaiting readiness is the only way to
/// dial in without guessing how long binding takes. The failure behaviour is tested first and hardest, because a
/// member that hung instead of faulting would turn every future bind error into somebody else's timeout — worse
/// than the guesswork it replaces.
/// </remarks>
public class ListeningPortTests
{
    #region Non-Public Data Members

    private static readonly TimeSpan Generous = TimeSpan.FromSeconds(10);

    // One exception left, and it is not a concession: this file has to contain the pattern in order to search
    // for it. The other two went when the HTTP transport moved to Kestrel — their whole reason was that
    // HttpListener takes a concrete port in its prefix and has no assigned-port form, so the HTTP tests had to
    // pre-allocate one and race whoever took it next. Every transport now binds 0 and reports back.
    //   ListeningPortTests.cs — this file.
    private static readonly string[] KnownExceptions = ["ListeningPortTests.cs"];

    #endregion

    #region Non-Public Properties/Methods

    private static TransportOptions Listener(Protocol protocol, int port = 0, string? host = null)
        => new() { Protocol = protocol, Role = TransportRole.Server, Port = port, Host = host };

    private static ITransportEndpoint Endpoint(TransportOptions options)
        => options.Protocol switch
        {
            Protocol.Tcp => new TcpTransport(options),
            Protocol.Udp => new UdpTransport(options),
            _ => new HttpTransport(options),
        };

    /// <summary>
    /// What the operating system says is bound right now, in the table the protocol actually appears in.
    /// </summary>
    private static IPEndPoint[] BoundListeners(Protocol protocol)
        => protocol == Protocol.Udp
            ? IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners()
            : IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();

    /// <summary>
    /// Drains a channel until it reports end of stream, which a closed socket is.
    /// </summary>
    private static async Task ReadUntilClosed(ITransportChannel channel, CancellationToken ct)
    {
        byte[] buffer = new byte[64];
        while (await channel.ReceiveAsync(buffer, ct) > 0)
        {
        }
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task TcpReportsThePortTheOperatingSystemAssigned()
    {
        using CancellationTokenSource cts = new(Generous);
        await using TcpTransport server = new(Listener(Protocol.Tcp));

        _ = server.ListenAsync((_, _) => Task.CompletedTask, cts.Token);
        int port = await server.ListeningPort.WaitAsync(cts.Token);

        Assert.NotEqual(0, port);
        Assert.InRange(port, 1, 65535);
    }

    [Fact]
    public async Task UdpReportsThePortTheOperatingSystemAssigned()
    {
        using CancellationTokenSource cts = new(Generous);
        await using UdpTransport server = new(Listener(Protocol.Udp));

        _ = server.ListenAsync((_, ct) => Task.Delay(Timeout.Infinite, ct), cts.Token);
        int port = await server.ListeningPort.WaitAsync(cts.Token);

        Assert.NotEqual(0, port);
        Assert.InRange(port, 1, 65535);
    }

    [Fact]
    public async Task TwoListenersAreAssignedDifferentPorts()
    {
        // The property that makes pre-allocating unnecessary: concurrent listeners cannot collide, because
        // neither released its port between being told the number and using it.
        using CancellationTokenSource cts = new(Generous);
        await using TcpTransport first = new(Listener(Protocol.Tcp));
        await using TcpTransport second = new(Listener(Protocol.Tcp));

        _ = first.ListenAsync((_, _) => Task.CompletedTask, cts.Token);
        _ = second.ListenAsync((_, _) => Task.CompletedTask, cts.Token);

        Assert.NotEqual(
            await first.ListeningPort.WaitAsync(cts.Token),
            await second.ListeningPort.WaitAsync(cts.Token));
    }

    /// <summary>
    /// A port already taken faults the task, in both socket transports.
    /// </summary>
    /// <remarks>
    /// UDP is here because binding is now two steps — construct on an address family, then bind the address —
    /// which is what buys the choice of address and also opens a window the single-argument constructor never
    /// had: a failure between them leaves a socket nobody closes. Contending for a taken port is the only way
    /// to enter that window from outside.
    /// </remarks>
    [Theory]
    [InlineData(Protocol.Tcp)]
    [InlineData(Protocol.Udp)]
    public async Task AFailedBindFaultsTheTaskRatherThanHangingOnIt(Protocol protocol)
    {
        using CancellationTokenSource cts = new(Generous);
        await using ITransportEndpoint holder = Endpoint(Listener(protocol));
        _ = holder.ListenAsync((_, ct) => Task.Delay(Timeout.Infinite, ct), cts.Token);
        int taken = await holder.ListeningPort.WaitAsync(cts.Token);

        await using ITransportEndpoint contender = Endpoint(Listener(protocol, taken));
        _ = contender.ListenAsync((_, ct) => Task.Delay(Timeout.Infinite, ct), cts.Token);

        // Awaited with a timeout so a regression to hanging fails here rather than stalling the suite.
        await Assert.ThrowsAnyAsync<Exception>(() => contender.ListeningPort.WaitAsync(cts.Token));
        Assert.True(contender.ListeningPort.IsFaulted, "a bind failure must fault the task, not leave it pending");
    }

    [Fact]
    public async Task AClientNeverReportsAListeningPort()
    {
        // A client binds nothing, so there is no port to report; completing it with the configured one would
        // state something untrue.
        await using TcpTransport client = new(
            new TransportOptions { Protocol = Protocol.Tcp, Role = TransportRole.Client, Host = "127.0.0.1", Port = 1 });

        await Assert.ThrowsAsync<TimeoutException>(
            () => client.ListeningPort.WaitAsync(TimeSpan.FromMilliseconds(200)));
    }

    [Fact]
    public async Task DisposingBeforeItBindsCancelsWaitersRatherThanStrandingThem()
    {
        TcpTransport server = new(Listener(Protocol.Tcp));
        Task<int> waiting = server.ListeningPort;

        await server.DisposeAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
    }

    /// <summary>
    /// A disposed endpoint refuses to listen rather than binding a socket nobody will stop.
    /// </summary>
    /// <remarks>
    /// This is the <em>race</em> between binding and disposal, with the timing taken out of it. Every transport
    /// acquires first and publishes afterwards — a socket exists before the field that lets a dispose find it — so
    /// a dispose arriving inside that window, without the guard, reads the field it was given, stops nothing, and
    /// leaves the socket the bind has just opened with nobody left to close it. Calling the two in order
    /// reaches the same branch without depending on luck: the endpoint binds, discovers the disposal, and stops
    /// what it just bound.
    /// </remarks>
    [Theory]
    [InlineData(Protocol.Tcp)]
    [InlineData(Protocol.Udp)]
    [InlineData(Protocol.Http)]
    public async Task ADisposedEndpointRefusesToListenRatherThanBindingASocketNobodyStops(Protocol protocol)
    {
        using CancellationTokenSource cts = new(Generous);

        // Not scoped with `await using`, which is this file's habit otherwise: disposing is the test's first
        // act, so the scope would only ever dispose a second time — and the endpoint holds nothing by then,
        // because the refusal below is the assertion that it let go of what it bound.
        ITransportEndpoint server = Endpoint(Listener(protocol));
        await server.DisposeAsync();

        Task listening = server.ListenAsync((_, _) => Task.CompletedTask, cts.Token);

        // Awaited with a timeout so the behaviour this replaced — bind anyway, then accept forever — fails here
        // rather than stalling the suite.
        await Assert.ThrowsAsync<ObjectDisposedException>(() => listening.WaitAsync(cts.Token));
    }

    /// <summary>
    /// Disposing a bound listener really closes its sockets, in both socket-holding transports.
    /// </summary>
    /// <remarks>
    /// The operating system's own listener table is the only oracle that observes the claim itself — that
    /// nothing is left bound — rather than a proxy for it, and on TCP it covers <em>both</em> loopback sockets,
    /// where asserting a refused connection would only ever reach whichever family the dial resolved. It is a
    /// regression pin rather than a reproduction: this half of the pair already worked, and it is what fails if
    /// the accept loop's <c>finally</c> goes back to reading a field that disposal has already emptied.
    /// </remarks>
    [Theory]
    [InlineData(Protocol.Tcp)]
    [InlineData(Protocol.Http)]
    public async Task DisposingAfterItBindsLeavesNothingListeningOnThatPort(Protocol protocol)
    {
        using CancellationTokenSource cts = new(Generous);
        ITransportEndpoint server = Endpoint(Listener(protocol));
        _ = server.ListenAsync((_, _) => Task.CompletedTask, cts.Token);
        int port = await server.ListeningPort.WaitAsync(cts.Token);

        await server.DisposeAsync();

        Assert.DoesNotContain(BoundListeners(protocol), bound => bound.Port == port);
    }

    /// <summary>
    /// Disposing a listening UDP endpoint ends the listen and closes the socket, with nothing cancelled.
    /// </summary>
    /// <remarks>
    /// UDP is the transport where this had to be tested on its own, because its one socket is both the listener
    /// and the channel's: the <c>UdpChannel</c> owned it and let go only when <c>onChannel</c> returned, which
    /// needed the caller's token, so disposal alone left it bound. The token here is never cancelled, which is
    /// the whole assertion — the listen ends because the endpoint was disposed and for no other reason.
    /// <para>
    /// The handler <em>reads</em> rather than waiting on the token, unlike its neighbours in this file. A
    /// handler that only waits cannot notice a closed socket, so the <c>Task.Delay(Timeout.Infinite, ct)</c>
    /// form would pass against precisely the implementation this exists to catch.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task DisposingAListeningUdpEndpointEndsItsListenLoopWithNothingCancelled()
    {
        using CancellationTokenSource cts = new(Generous);
        UdpTransport server = new(Listener(Protocol.Udp));

        Task listening = server.ListenAsync(ReadUntilClosed, CancellationToken.None);
        int port = await server.ListeningPort.WaitAsync(cts.Token);

        await server.DisposeAsync();

        // Awaited with a timeout so the behaviour this replaced — a listen only a cancellation could end —
        // fails here rather than stalling the suite.
        await listening.WaitAsync(cts.Token);
        Assert.DoesNotContain(BoundListeners(Protocol.Udp), bound => bound.Port == port);
    }

    /// <summary>
    /// A host no listener can bind faults the task, in every transport.
    /// </summary>
    /// <remarks>
    /// The reason this is here rather than only in <c>ServerBindingTests</c>: resolving the host <em>outside</em>
    /// each transport's try block reads perfectly and leaves a waiter on <see cref="ITransportEndpoint.ListeningPort"/>
    /// hanging forever on a listener that will never arrive, which is the failure this whole file exists to
    /// prevent. Only driving the transport can tell the two arrangements apart.
    /// </remarks>
    [Theory]
    [InlineData(Protocol.Tcp)]
    [InlineData(Protocol.Udp)]
    [InlineData(Protocol.Http)]
    public async Task AHostThatCannotBeBoundFaultsTheTaskRatherThanHangingOnIt(Protocol protocol)
    {
        using CancellationTokenSource cts = new(Generous);
        await using ITransportEndpoint server = Endpoint(Listener(protocol, host: "not a host"));

        _ = server.ListenAsync((_, _) => Task.CompletedTask, cts.Token);

        // Awaited with a timeout so a regression to hanging fails here rather than stalling the suite.
        await Assert.ThrowsAnyAsync<Exception>(() => server.ListeningPort.WaitAsync(cts.Token));
        Assert.True(server.ListeningPort.IsFaulted, "an unbindable host must fault the task, not leave it pending");
    }

    /// <summary>
    /// A TCP listener that defaulted to loopback answers on both families.
    /// </summary>
    /// <remarks>
    /// The companion IPv6 socket exists for one reason: a client asking for <c>localhost</c> resolves <c>::1</c>
    /// first on Windows, and against an IPv4-only listener it waits for that to fail — a stall on every
    /// connection, where dialling the address has none. **Reachability is asserted rather than the latency**,
    /// because an elapsed-time bound tests the machine; but if the companion ever stops binding, the only symptom in
    /// production is that latency, and nothing else here would notice.
    /// <para>
    /// Dialled with a bare <see cref="TcpClient"/> rather than this repo's own client transport: the claim is
    /// that the operating system accepted a connection on that address, and a partner sharing our code could
    /// agree with us about a socket neither of them opened.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public async Task ALoopbackTcpListenerAnswersOnBothFamilies(string dial)
    {
        using CancellationTokenSource cts = new(Generous);
        await using TcpTransport server = new(Listener(Protocol.Tcp));

        _ = server.ListenAsync((_, _) => Task.CompletedTask, cts.Token);
        int port = await server.ListeningPort.WaitAsync(cts.Token);

        using TcpClient client = new();
        await client.ConnectAsync(dial, port, cts.Token);

        Assert.True(client.Connected, $"a loopback listener should accept a connection on {dial}");
    }

    /// <summary>
    /// An address the caller names is bound as itself, in either family.
    /// </summary>
    /// <remarks>
    /// <c>::1</c> is the row that earns this: the mapping test can only assert which address was chosen, and an
    /// IPv6 address reaches the socket through a different constructor path in both socket transports. Binding
    /// it for real is the only way to know that path works.
    /// </remarks>
    [Theory]
    [InlineData(Protocol.Tcp, "127.0.0.1")]
    [InlineData(Protocol.Tcp, "::1")]
    [InlineData(Protocol.Udp, "127.0.0.1")]
    [InlineData(Protocol.Udp, "::1")]
    public async Task AnExplicitLoopbackAddressBinds(Protocol protocol, string host)
    {
        using CancellationTokenSource cts = new(Generous);
        await using ITransportEndpoint server = Endpoint(Listener(protocol, host: host));

        _ = server.ListenAsync((_, _) => Task.CompletedTask, cts.Token);
        int port = await server.ListeningPort.WaitAsync(cts.Token);

        Assert.InRange(port, 1, 65535);
    }

    [Fact]
    public void OnlyTheKnownExceptionsTakeAPortTheyThenHaveToGiveBack()
    {
        // Bind zero, stop the listener, hand the number on: racy by construction, because the port is genuinely
        // free again before the caller uses it. Checked over the *source* because the tempting thing, when a test
        // needs a port, is to write that helper again — this found two more copies of it than a search for the
        // helper's name did, since they had each named it something different.
        string[] offenders =
        [
            .. Directory.EnumerateFiles(RepositoryRoot.Find(), "*.cs", SearchOption.AllDirectories)
                .Where(f => f.Contains($"{Path.DirectorySeparatorChar}tests{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                .Where(f => File.ReadAllText(f).Contains("IPAddress.Loopback, 0)", StringComparison.Ordinal))
                .Select(f => Path.GetFileName(f))
                .Where(f => !KnownExceptions.Contains(f, StringComparer.Ordinal)),
        ];

        Assert.Empty(offenders);
    }

    #endregion
}
