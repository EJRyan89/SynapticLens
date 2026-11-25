using System.Net;
using System.Net.Sockets;
using SynapticLens.Core.Models;

namespace SynapticLens.Core.Net;

/// <summary>
/// Connectionless UDP transport. Client sends datagrams to the remote and reads reply datagrams;
/// Server binds a port and surfaces a single channel over which datagrams (one message each) flow.
/// One datagram = one message — no stream framing.
/// </summary>
/// <remarks>
/// <b>Never encrypted.</b> .NET has no DTLS, so an endpoint configured with <see cref="TransportOptions.Encrypted"/>
/// refuses to dial or bind, named <see cref="TransportFailureKinds.EncryptionUnsupported"/>. Ignoring the flag
/// would send plaintext under a descriptor that reports encryption, and this tool's job is to tell the truth about
/// what went over the wire.
/// </remarks>
public sealed class UdpTransport : ITransportEndpoint
{
    #region Non-Public Data Members

    private readonly TransportOptions _options;
    private readonly TaskCompletionSource<int> _listeningPort =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _lifetime = new();
    private UdpClient? _socket;
    private bool _disposed;
    private int _activeConnections;

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Publishes the socket just bound, unless disposal got here first.
    /// </summary>
    /// <remarks>
    /// The reference exists for disposal and for nothing else — the <see cref="UdpChannel"/> below is still what
    /// reads and writes this socket, and still closes it on the way out. Holding it here is what lets a dispose
    /// end a listener on its own, rather than leaving it bound until somebody cancels the token.
    /// </remarks>
    private bool TryPublish(UdpClient socket)
    {
        lock (_lifetime)
        {
            if (_disposed)
            {
                return false;
            }

            _socket = socket;
            return true;
        }
    }

    #endregion

    #region Public Interface

    public UdpTransport(TransportOptions options)
        => _options = options;

    public TransportRole Role
        => _options.Role;
    public int ActiveConnections
        => _activeConnections;

    /// <inheritdoc/>
    public Task<int> ListeningPort
        => _listeningPort.Task;

    public Task<ITransportChannel> OpenAsync(CancellationToken ct = default)
    {
        if (_options.Role != TransportRole.Client)
        {
            throw new InvalidOperationException("OpenAsync is only valid for a Client-role endpoint.");
        }

        if (_options.Encrypted)
        {
            throw TransportFailures.EncryptionUnsupported(_options.Protocol);
        }

        if (string.IsNullOrWhiteSpace(_options.Host))
        {
            throw TransportFailures.HostRequired(_options.Protocol);
        }

        UdpClient udp = new();
        udp.Connect(_options.Host!, _options.Port);
        Interlocked.Increment(ref _activeConnections);
        return Task.FromResult<ITransportChannel>(
            new UdpChannel(udp, $"{_options.Host}:{_options.Port}", () => Interlocked.Decrement(ref _activeConnections)));
    }

    public async Task ListenAsync(Func<ITransportChannel, CancellationToken, Task> onChannel, CancellationToken ct = default)
    {
        if (_options.Role != TransportRole.Server)
        {
            throw new InvalidOperationException("ListenAsync is only valid for a Server-role endpoint.");
        }

        UdpClient udp;
        IPEndPoint local;

        // Held separately so a failure between construction and binding still closes the socket. `new
        // UdpClient(port)` bound in its constructor and so had nothing to leak; constructing and binding as two
        // steps is what buys the choice of address, and it buys this obligation with it.
        UdpClient? pending = null;
        try
        {
            // Inside the try, not before it: a host that cannot be bound is a bind failure like any other, and
            // resolving it outside would leave a waiter on ListeningPort hanging on a listener that never
            // arrives — the case the catch below exists for. The encryption refusal is inside for the same reason.
            if (_options.Encrypted)
            {
                throw TransportFailures.EncryptionUnsupported(_options.Protocol);
            }

            ServerBind bind = ServerBinding.For(_options);
            IPAddress address = ServerBinding.SocketAddressFor(bind);

            // Constructed on the address family and bound explicitly, rather than `new UdpClient(port)`, which
            // takes every interface and offers no way to say otherwise.
            pending = new UdpClient(address.AddressFamily);
            if (ServerBinding.IsDualStack(bind))
            {
                // Before Bind: IPV6_V6ONLY cannot be changed afterwards.
                pending.Client.DualMode = true;
            }

            pending.Client.Bind(new IPEndPoint(address, _options.Port));
            local = (IPEndPoint)pending.Client.LocalEndPoint!;
            udp = pending;

            // Disposal getting here first is thrown rather than cleaned up on the spot: the catch below already
            // disposes `pending` for a failed bind, and closing a socket nobody can use is the same remedy
            // whichever way the call arrived at it.
            bool published = TryPublish(udp);
            ObjectDisposedException.ThrowIf(!published, this);

            _listeningPort.TrySetResult(local.Port);
        }
        catch (Exception ex)
        {
            pending?.Dispose();
            _listeningPort.TrySetException(ex);
            throw;
        }

        Interlocked.Increment(ref _activeConnections);

        // The endpoint actually bound, rather than a hardcoded wildcard: this string is what a feed shows, and
        // describing a loopback socket as 0.0.0.0 would misreport exactly the reach this binding controls.
        await using UdpChannel channel =
            new(udp, local.ToString(), () => Interlocked.Decrement(ref _activeConnections));
        await onChannel(channel, ct).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync()
    {
        UdpClient? socket;
        lock (_lifetime)
        {
            _disposed = true;
            socket = _socket;
            _socket = null;
        }

        // Outside the lock, which only ever guards the swap. Closing it faults the channel's receive pump, which
        // its reader reports as end of stream — so the listen unwinds through its ordinary exit and disposes the
        // channel, rather than being torn down from underneath one.
        socket?.Dispose();
        _listeningPort.TrySetCanceled();
        return ValueTask.CompletedTask;
    }

    #endregion
}
