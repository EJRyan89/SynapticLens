using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using SynapticLens.Core.Models;

namespace SynapticLens.Core.Net;

/// <summary>
/// TCP transport. Client role dials out (with bounded reconnect backoff); Server role accepts
/// concurrent connections. Optional TLS via <see cref="SslStream"/>, server cert from the OS store,
/// optional client cert (mTLS), pinning, and a dev/test escape hatch for server-cert validation.
/// </summary>
public sealed class TcpTransport : ITransportEndpoint
{
    #region Non-Public Data Members

    private static readonly int[] BackoffMs = [100, 200, 400, 800, 1600];

    private readonly TransportOptions _options;
    private readonly ICertificateSource? _certs;
    private readonly TaskCompletionSource<int> _listeningPort =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _lifetime = new();
    private TcpListener[] _listeners = [];
    private bool _disposed;
    private int _activeConnections;

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Binds the listeners this endpoint's configuration calls for, primary first.
    /// </summary>
    /// <remarks>
    /// <b>Loopback takes two sockets, and this is measured rather than tidy.</b> A client asking for
    /// <c>localhost</c> resolves <c>::1</c> first on Windows and waits for that connection to fail before
    /// falling back to IPv4 — <b>2044 ms per connection</b> against a listener bound to <c>127.0.0.1</c> alone,
    /// versus 0.2 ms by address. A dual-mode socket does not fix it: one bound to <c>::1</c> refuses IPv4
    /// outright, so the flag buys nothing here. Kestrel solves it with <c>ListenLocalhost</c>, which is two
    /// sockets wearing one call; this is the same arrangement written out.
    /// <para>
    /// The IPv6 companion is <b>best effort</b>. It binds the port the primary was given, so it works for an
    /// assigned port too, and a machine with IPv6 off or that port already taken on <c>::1</c> keeps the IPv4
    /// listener rather than failing to listen at all. What is lost when it does not bind is the latency above,
    /// never reach — every client can still connect.
    /// </para>
    /// </remarks>
    private TcpListener[] StartListeners(ServerBind bind)
    {
        List<TcpListener> started = [];
        try
        {
            TcpListener primary = new(ServerBinding.SocketAddressFor(bind), _options.Port);
            if (ServerBinding.IsDualStack(bind))
            {
                // Before Start, which is where the bind happens: IPV6_V6ONLY cannot be changed afterwards.
                primary.Server.DualMode = true;
            }

            primary.Start();
            started.Add(primary);

            if (bind.Scope != ServerBindScope.Loopback || !Socket.OSSupportsIPv6)
            {
                return [.. started];
            }

            try
            {
                TcpListener companion = new(IPAddress.IPv6Loopback, ((IPEndPoint)primary.LocalEndpoint).Port);
                companion.Start();
                started.Add(companion);
            }
            catch (SocketException)
            {
                /* IPv4 loopback alone; see the remarks above for what that costs and what it does not */
            }

            return [.. started];
        }
        catch
        {
            foreach (TcpListener listener in started)
            {
                listener.Stop();
            }

            throw;
        }
    }

    /// <summary>
    /// Stops every listener in a set, written once because three callers need it.
    /// </summary>
    private static void StopAll(TcpListener[] listeners)
    {
        foreach (TcpListener listener in listeners)
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// Publishes the listeners just bound, unless disposal got here first.
    /// </summary>
    /// <remarks>
    /// The field can only be assigned once the sockets exist, so the window between the two is inherent and the
    /// guard is what closes it: without it, a dispose landing inside reads the empty array it was given, stops
    /// nothing, and leaves the bind's sockets with nobody to close them. A lock alone would not fix that — it
    /// orders the two calls but still lets the dispose finish first and the bind publish into an endpoint that
    /// is already gone. The flag is what makes the losing caller responsible for what it opened.
    /// </remarks>
    private bool TryPublish(TcpListener[] listeners)
    {
        lock (_lifetime)
        {
            if (_disposed)
            {
                return false;
            }

            _listeners = listeners;
            return true;
        }
    }

    /// <summary>
    /// The certificate an encrypted listener presents, or <see langword="null"/> for a plain one.
    /// </summary>
    /// <remarks>
    /// <b>Resolved once, before the bind, and never per connection.</b> A certificate that is missing is a fault
    /// of the <i>listener</i>, so it has to fail the start, where <see cref="ListeningPort"/> carries it to the
    /// row that started it. Resolved inside <see cref="HandleClientAsync"/> instead, it would throw into the catch
    /// that rightly swallows a single peer's failed handshake: the listener would bind, read <c>Listening</c>,
    /// and close every client without a word. It is the order Kestrel keeps for <see cref="HttpTransport"/>, which
    /// resolves its certificate when it binds.
    /// </remarks>
    private X509Certificate2? ResolveServerCertificate()
        => !_options.Encrypted
            ? null
            : ServerCertificate ?? _certs?.Find(_options.ServerCertificateId)
                ?? throw TransportFailures.ServerCertificateUnavailable();

    private async Task AcceptLoopAsync(
        TcpListener listener, X509Certificate2? serverCert, Func<ITransportChannel, CancellationToken, Task> onChannel,
        CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            _ = HandleClientAsync(client, serverCert, onChannel, ct);
        }
    }

    /// <summary>
    /// Serves one accepted connection, handshaking first when the listener is encrypted.
    /// </summary>
    /// <remarks>
    /// The catch is for <i>this peer's</i> failures — a handshake it botched, a connection it reset — and dropping
    /// the one client is the whole of the right response. Nothing that belongs to the listener may be decided in
    /// here, which is why <paramref name="serverCert"/> arrives already resolved.
    /// </remarks>
    private async Task HandleClientAsync(
        TcpClient client, X509Certificate2? serverCert, Func<ITransportChannel, CancellationToken, Task> onChannel,
        CancellationToken ct)
    {
        Interlocked.Increment(ref _activeConnections);
        string remote = client.Client.RemoteEndPoint?.ToString() ?? "unknown";
        try
        {
            Stream stream = client.GetStream();
            if (serverCert is not null)
            {
                stream = await AuthenticateServerAsync(stream, serverCert, ct).ConfigureAwait(false);
            }

            await using StreamChannel channel = new(client, stream, remote);
            await onChannel(channel, ct).ConfigureAwait(false);
        }
        catch
        {
            client.Dispose();
        }
        finally
        {
            Interlocked.Decrement(ref _activeConnections);
        }
    }

    private async Task<SslStream> AuthenticateClientAsync(Stream inner, CancellationToken ct)
    {
        SslStream ssl = new(inner, leaveInnerStreamOpen: false, ValidateServerCert);
        X509CertificateCollection clientCerts = [];
        X509Certificate2? clientCert = ClientCertificate ?? _certs?.Find(_options.ClientCertificateId);
        if (clientCert is not null)
        {
            clientCerts.Add(clientCert);
        }

        SslClientAuthenticationOptions authOptions = new()
        {
            TargetHost = _options.Host ?? "localhost",
            ClientCertificates = clientCerts,
            RemoteCertificateValidationCallback = ValidateServerCert
        };
        await ssl.AuthenticateAsClientAsync(authOptions, ct).ConfigureAwait(false);
        return ssl;
    }

    private async Task<SslStream> AuthenticateServerAsync(
        Stream inner, X509Certificate2 serverCert, CancellationToken ct)
    {
        SslStream ssl = new(inner, leaveInnerStreamOpen: false);
        SslServerAuthenticationOptions authOptions = new()
        {
            ServerCertificate = serverCert,
            ClientCertificateRequired = _options.RequireClientCert,
            // Presence alone without a pin, the pinned certificate alone with one — ThumbprintPin.AdmitsClient.
            RemoteCertificateValidationCallback = (_, cert, _, _) => ThumbprintPin.AdmitsClient(_options, cert)
        };
        await ssl.AuthenticateAsServerAsync(authOptions, ct).ConfigureAwait(false);
        return ssl;
    }

    private bool ValidateServerCert(object sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
    {
        if (!_options.ValidateServerCertificate)
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(_options.ExpectedServerThumbprint))
        {
            return ThumbprintPin.Matches(certificate, _options.ExpectedServerThumbprint);
        }

        return errors == SslPolicyErrors.None;
    }

    #endregion

    #region Public Interface

    public TcpTransport(TransportOptions options, ICertificateSource? certs = null)
    {
        _options = options;
        _certs = certs;
    }

    /// <summary>
    /// Test/override hook: server certificate presented to clients (else resolved from the store by thumbprint).
    /// </summary>
    public X509Certificate2? ServerCertificate { get; set; }

    /// <summary>
    /// Test/override hook: client certificate presented for mTLS (else resolved from the store by thumbprint).
    /// </summary>
    public X509Certificate2? ClientCertificate { get; set; }

    public TransportRole Role
        => _options.Role;
    public int ActiveConnections
        => _activeConnections;

    /// <inheritdoc/>
    public Task<int> ListeningPort
        => _listeningPort.Task;

    public async Task<ITransportChannel> OpenAsync(CancellationToken ct = default)
    {
        if (_options.Role != TransportRole.Client)
        {
            throw new InvalidOperationException("OpenAsync is only valid for a Client-role endpoint.");
        }

        if (string.IsNullOrWhiteSpace(_options.Host))
        {
            throw TransportFailures.HostRequired(_options.Protocol);
        }

        Exception? last = null;
        for (int attempt = 0; attempt <= BackoffMs.Length; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            TcpClient client = new();
            try
            {
                await client.ConnectAsync(_options.Host!, _options.Port, ct).ConfigureAwait(false);
                Stream stream = client.GetStream();
                if (_options.Encrypted)
                {
                    stream = await AuthenticateClientAsync(stream, ct).ConfigureAwait(false);
                }

                return new StreamChannel(client, stream, client.Client.RemoteEndPoint?.ToString() ?? _options.Host!);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
                client.Dispose();
                if (attempt < BackoffMs.Length)
                {
                    await Task.Delay(BackoffMs[attempt], ct).ConfigureAwait(false);
                }
            }
        }
        throw TransportFailures.ConnectFailed(_options.Host, _options.Port, last);
    }

    public async Task ListenAsync(Func<ITransportChannel, CancellationToken, Task> onChannel, CancellationToken ct = default)
    {
        if (_options.Role != TransportRole.Server)
        {
            throw new InvalidOperationException("ListenAsync is only valid for a Server-role endpoint.");
        }

        TcpListener[] listeners;
        X509Certificate2? serverCert;
        try
        {
            // Both inside the try, not before it: a host that cannot be bound and a certificate that cannot be
            // found are bind failures like any other, and resolving either outside would leave a waiter on
            // ListeningPort hanging on a listener that never arrives — the case the catch below exists for. The
            // certificate comes first so a listener that could never complete a handshake never binds at all.
            serverCert = ResolveServerCertificate();
            listeners = StartListeners(ServerBinding.For(_options));
            if (!TryPublish(listeners))
            {
                // Disposal got here first, so nothing else will ever reach these sockets: the ones this call
                // just opened are its own to close. Checked after binding rather than before, so a disposed
                // endpoint and one disposed mid-bind take the single path, and it is the path the tests drive.
                StopAll(listeners);
                throw new ObjectDisposedException(nameof(TcpTransport));
            }

            _listeningPort.TrySetResult(((IPEndPoint)listeners[0].LocalEndpoint).Port);
        }
        catch (Exception ex)
        {
            // Surfaced to whoever is waiting to dial in, so a bind failure reads as a bind failure rather than
            // as their timeout expiring for no stated reason.
            _listeningPort.TrySetException(ex);
            throw;
        }

        try
        {
            await Task.WhenAll([.. listeners.Select(l => AcceptLoopAsync(l, serverCert, onChannel, ct))])
                .ConfigureAwait(false);
        }
        finally
        {
            // The local rather than the field: a dispose that arrived while this was accepting has already
            // emptied the field, and stopping what it holds now would stop nothing at all.
            StopAll(listeners);
        }
    }

    public ValueTask DisposeAsync()
    {
        TcpListener[] listeners;
        lock (_lifetime)
        {
            _disposed = true;
            listeners = _listeners;
            _listeners = [];
        }

        // Outside the lock, which only ever guards the swap — stopping a socket is not this endpoint's business
        // to serialize, and a bind racing this one has already been made responsible for its own.
        StopAll(listeners);
        _listeningPort.TrySetCanceled();
        return ValueTask.CompletedTask;
    }

    #endregion
}
