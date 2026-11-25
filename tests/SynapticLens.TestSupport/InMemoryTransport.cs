using SynapticLens.Core.Models;
using SynapticLens.Core.Net;

namespace SynapticLens.TestSupport;

/// <summary>
/// An <see cref="ITransportEndpoint"/> that carries bytes in memory instead of over a socket.
/// </summary>
/// <remarks>
/// For tests where a socket is *incidental* — reached through to get at a receiver's status transitions, a
/// stream's lifecycle, or an ACK decision. It buys determinism rather than speed: no firewall prompt, no
/// dependence on a sandbox permitting binds, and no multi-second connect backoff when a test wants a connection
/// to fail.
/// <para>
/// **It is not a substitute for the transport layer's own tests.** Partial-read reassembly, MLLP framing across
/// segment boundaries, datagram boundaries, connection reset, the bind/port contract and TLS handshakes are what
/// the transports exist to handle, so asserting them against this would assert our own assumptions back at us.
/// Those keep real sockets — `Architecture.Tests/TestsDoNotOpenSocketsTests` names the files that may.
/// </para>
/// <para>
/// **Hand-written rather than an NSubstitute double because it has to work, not just answer.** It hands a listener
/// its channel, reports a bound port only once listening has begun, and counts the connections still open — state
/// that runs across several calls and back again. As a substitute, all of it would be re-implemented inside
/// `When().Do()` callbacks, which is this class with the structure taken out.
/// </para>
/// </remarks>
public sealed class InMemoryTransport : ITransportEndpoint
{
    #region Non-Public Data Members

    /// <summary>
    /// A port number that is plausible and never bound — nothing here touches the network stack.
    /// </summary>
    private const int SyntheticPort = 51000;

    private readonly TaskCompletionSource<int> _listeningPort =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ITransportChannel? _dialled;
    private Func<ITransportChannel, CancellationToken, Task>? _onChannel;
    private CancellationToken _listenToken = CancellationToken.None;
    private int _activeConnections;

    #endregion

    #region Non-Public Properties/Methods

    private InMemoryTransport(TransportRole role, ITransportChannel? dialled)
    {
        Role = role;
        _dialled = dialled;
    }

    private async Task ServeAsync(ITransportChannel serverSide, CancellationToken ct)
    {
        Interlocked.Increment(ref _activeConnections);
        try
        {
            await _onChannel!(serverSide, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            /* the listener is shutting down */
        }
        finally
        {
            Interlocked.Decrement(ref _activeConnections);
        }
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// A Server-role endpoint. Call <see cref="ConnectAsync"/> to deliver it a connection.
    /// </summary>
    public static InMemoryTransport Listener()
        => new(TransportRole.Server, dialled: null);

    /// <summary>
    /// A Client-role endpoint whose <see cref="OpenAsync"/> hands back <paramref name="channel"/>.
    /// </summary>
    /// <remarks>
    /// Its <see cref="ListeningPort"/> never completes, because a real client's never does — it binds nothing.
    /// Getting that wrong is what a test of "start does not wait to bind" would otherwise fail to notice.
    /// </remarks>
    public static InMemoryTransport Dialler(ITransportChannel channel)
        => new(TransportRole.Client, channel);

    /// <inheritdoc/>
    public TransportRole Role { get; }

    /// <inheritdoc/>
    public int ActiveConnections
        => _activeConnections;

    /// <inheritdoc/>
    public Task<int> ListeningPort
        => _listeningPort.Task;

    /// <summary>
    /// Opens a connection to this listener and returns the caller's end of it.
    /// </summary>
    /// <remarks>
    /// Stands in for constructing a real client transport and opening it, so a migrated test keeps its shape.
    /// The listener's handler is started on the other end and left running; awaiting it here would deadlock,
    /// since a receive loop only ends when the channel closes.
    /// </remarks>
    public Task<ITransportChannel> ConnectAsync()
    {
        if (Role != TransportRole.Server)
        {
            throw new InvalidOperationException("ConnectAsync is only valid on a Listener.");
        }

        if (_onChannel is null)
        {
            throw new InvalidOperationException(
                "Nothing is listening yet — await ListeningPort before connecting, as a real client must.");
        }

        (ITransportChannel serverSide, ITransportChannel clientSide) = DuplexChannel.Pair();
        // Fire-and-forget, as a real listener's accept loop treats a connection: the handler runs a receive
        // loop that only ends when the channel closes, so nothing here can await it. The token cancels it.
        _ = ServeAsync(serverSide, _listenToken);
        return Task.FromResult(clientSide);
    }

    /// <inheritdoc/>
    public Task<ITransportChannel> OpenAsync(CancellationToken ct = default)
        => Role == TransportRole.Client
            ? Task.FromResult(_dialled!)
            : throw new InvalidOperationException("OpenAsync is only valid for a Client-role endpoint.");

    /// <inheritdoc/>
    public Task ListenAsync(Func<ITransportChannel, CancellationToken, Task> onChannel, CancellationToken ct = default)
    {
        if (Role != TransportRole.Server)
        {
            throw new InvalidOperationException("ListenAsync is only valid for a Server-role endpoint.");
        }

        _onChannel = onChannel;
        _listenToken = ct;
        _listeningPort.TrySetResult(SyntheticPort);
        // Stays alive until cancelled, the shape every real transport's ListenAsync has.
        return Task.Delay(Timeout.Infinite, ct).ContinueWith(static _ => { }, TaskScheduler.Default);
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        _listeningPort.TrySetCanceled();
        return ValueTask.CompletedTask;
    }

    #endregion
}
