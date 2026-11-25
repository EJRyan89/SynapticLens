using System.Net;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SynapticLens.Core.Models;

namespace SynapticLens.Core.Net;

/// <summary>
/// HTTP transport. Client POSTs each message as the request body and exposes the response body
/// (the ACK) via Receive. Server hosts a Kestrel endpoint; each POST becomes a short-lived channel:
/// Receive yields the request body across as many reads as it takes, Send writes the response body. A body
/// larger than <see cref="MaxMessageBytes"/> is refused in both roles.
/// </summary>
/// <remarks>
/// The Server role runs on Kestrel rather than <see cref="HttpListener"/>. HttpListener cannot take a
/// certificate from the application — HTTPS requires one bound to the port with <c>netsh http add sslcert</c>
/// and a URL ACL — has no way to demand a client certificate, and cannot bind port 0. All three mattered:
/// the server-certificate selection and <c>RequireClientCert</c> were accepted and silently ignored on this
/// transport, and every HTTP test had to pre-allocate a port and hope nothing else took it.
/// </remarks>
public sealed class HttpTransport : ITransportEndpoint
{
    #region Non-Public Data Members

    // internal rather than private: HttpClientChannel and HttpServerChannel live in their own files now and both
    // set this media type, so it stays owned by the transport but has to be reachable from them.
    internal const string ContentType = "application/hl7-v2";

    private readonly TransportOptions _options;
    private readonly ICertificateSource? _certs;
    private readonly TaskCompletionSource<int> _listeningPort =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _lifetime = new();
    private WebApplication? _host;
    private bool _disposed;
    private int _activeConnections;

    #endregion

    #region Non-Public Properties/Methods

    private string Scheme
        => _options.Encrypted ? "https" : "http";
    private string Path
        => string.IsNullOrEmpty(_options.HttpPath) ? "/" : _options.HttpPath;

    private async Task HandleRequestAsync(HttpContext context, Func<ITransportChannel, CancellationToken, Task> onChannel, CancellationToken ct)
    {
        Interlocked.Increment(ref _activeConnections);
        try
        {
            await using HttpServerChannel channel = new(context, MaxMessageBytes);
            await onChannel(channel, ct).ConfigureAwait(false);
        }
        catch (TransportFailureException ex) when (ex.Kind == TransportFailureKinds.MessageTooLarge)
        {
            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            }
        }
        catch
        {
            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = 500;
            }
        }
        finally
        {
            Interlocked.Decrement(ref _activeConnections);
        }
    }

    /// <summary>
    /// Binds where <see cref="ServerBinding"/> says, in Kestrel's own vocabulary.
    /// </summary>
    /// <remarks>
    /// The decision is shared with the other two transports; only its expression is here, and Kestrel can say one
    /// thing a bare socket cannot.
    /// <para>
    /// <c>localhost</c> has to reach **both** loopbacks. A prefix of <c>http://localhost:port/</c> did, and
    /// binding only <see cref="IPAddress.Loopback"/> instead does not: a client asking for "localhost" resolves
    /// <c>::1</c> first on Windows, waits for that connection to fail, and only then falls back to IPv4 — about
    /// two seconds *per connection*, which is exactly what our own simulator dialling our own receiver would
    /// have paid. `ListenLocalhost` binds both, on one port.
    /// </para>
    /// <para>
    /// Port 0 is the exception, and cannot be otherwise: two sockets asking the operating system to choose get
    /// two different numbers, and `ListeningPort` can only report one. An assigned port therefore binds IPv4
    /// loopback alone — acceptable because a caller who did not choose the port has to be told it
    /// programmatically anyway, and will connect to what it is told.
    /// </para>
    /// </remarks>
    private void Bind(KestrelServerOptions kestrel, Action<ListenOptions> configure)
    {
        ServerBind bind = ServerBinding.For(_options);
        if (bind.Scope == ServerBindScope.AnyInterface)
        {
            kestrel.ListenAnyIP(_options.Port, configure);
            return;
        }

        if (bind.Scope == ServerBindScope.Loopback && _options.Port != 0)
        {
            kestrel.ListenLocalhost(_options.Port, configure);
            return;
        }

        kestrel.Listen(ServerBinding.SocketAddressFor(bind), _options.Port, configure);
    }

    /// <summary>
    /// Stops and releases a host, best effort, written once because both callers need it.
    /// </summary>
    private static async Task StopHostAsync(WebApplication? host)
    {
        try
        {
            if (host is not null)
            {
                await host.StopAsync().ConfigureAwait(false);
                await host.DisposeAsync().ConfigureAwait(false);
            }
        }
        catch
        {
            /* best effort */
        }
    }

    /// <summary>
    /// Publishes the host just started, unless disposal got here first.
    /// </summary>
    /// <remarks>
    /// The same window <see cref="TcpTransport"/> has, and wider: a dispose can arrive any time from this call's
    /// first statement through <c>StartAsync</c>, before there is a host to stop, and without the flag it would
    /// stop nothing and leave a server listening. The flag is what makes the caller that loses the race
    /// responsible for the host it started.
    /// </remarks>
    private bool TryPublish(WebApplication host)
    {
        lock (_lifetime)
        {
            if (_disposed)
            {
                return false;
            }

            _host = host;
            return true;
        }
    }

    /// <summary>
    /// The port Kestrel actually bound, which differs from the configured one whenever that was 0.
    /// </summary>
    private int BoundPort(WebApplication host)
    {
        if (_options.Port != 0)
        {
            return _options.Port;
        }

        IServerAddressesFeature? addresses = host.Services.GetService<IServer>()?.Features.Get<IServerAddressesFeature>();
        string? bound = addresses?.Addresses.FirstOrDefault();
        return bound is not null && Uri.TryCreate(bound, UriKind.Absolute, out Uri? uri)
            ? uri.Port
            : throw new InvalidOperationException("Kestrel did not report a bound address.");
    }

    /// <summary>
    /// TLS for the listener, mirroring <see cref="TcpTransport"/>: an injected certificate wins, otherwise the
    /// configured thumbprint is resolved from the store.
    /// </summary>
    private void ConfigureHttps(HttpsConnectionAdapterOptions https)
    {
        https.ServerCertificate = ServerCertificate ?? _certs?.Find(_options.ServerCertificateId)
            ?? throw TransportFailures.ServerCertificateUnavailable();

        // Same rule as TcpTransport.AuthenticateServerAsync, from the same place: when a client certificate is
        // demanded, any certificate satisfies it unless one is pinned, and then only that one does. The chain is
        // deliberately not walked, because these are commonly self-signed or privately issued in the deployments
        // this targets — which is why the pin, not a chain, is what says whose certificate it is.
        https.ClientCertificateMode = _options.RequireClientCert
            ? ClientCertificateMode.RequireCertificate
            : ClientCertificateMode.NoCertificate;
        https.ClientCertificateValidation = (cert, _, _) => ThumbprintPin.AdmitsClient(_options, cert);
    }

    #endregion

    #region Public Interface

    public HttpTransport(TransportOptions options, ICertificateSource? certs = null)
    {
        _options = options;
        _certs = certs;
    }

    /// <summary>
    /// A client certificate supplied directly, taking precedence over <c>ClientCertificateId</c>.
    /// </summary>
    public X509Certificate2? ClientCertificate { get; set; }

    /// <summary>
    /// A server certificate supplied directly, taking precedence over <c>ServerCertificateId</c>.
    /// </summary>
    /// <remarks>
    /// Mirrors <see cref="TcpTransport.ServerCertificate"/>, and exists for the same reason: it is the seam a
    /// test uses to serve TLS without reaching into the machine's certificate store.
    /// </remarks>
    public X509Certificate2? ServerCertificate { get; set; }

    /// <summary>
    /// The largest body, in bytes, this endpoint delivers in either role. A larger one is refused by name:
    /// the Server role answers 413 and the Client role fails the send as <c>MessageTooLarge</c>.
    /// </summary>
    /// <remarks>
    /// Defaults to <see cref="TransportLimits.MaxMessageBytes"/>, the bound MLLP holds to. Settable only so a test
    /// can reach the bound without moving that much data; it is not an option a user configures.
    /// </remarks>
    public int MaxMessageBytes { get; init; } = TransportLimits.MaxMessageBytes;

    public TransportRole Role
        => _options.Role;
    public int ActiveConnections
        => _activeConnections;

    /// <inheritdoc/>
    /// <remarks>
    /// Reports the port Kestrel bound, so <c>Port = 0</c> works here exactly as it does on TCP and UDP. An
    /// <see cref="HttpListener"/> could only ever echo the configured port — a prefix takes a concrete number and
    /// has no equivalent of binding zero — which is why the transport is not built on one.
    /// </remarks>
    public Task<int> ListeningPort
        => _listeningPort.Task;

    public Task<ITransportChannel> OpenAsync(CancellationToken ct = default)
    {
        if (_options.Role != TransportRole.Client)
        {
            throw new InvalidOperationException("OpenAsync is only valid for a Client-role endpoint.");
        }

        if (string.IsNullOrWhiteSpace(_options.Host))
        {
            throw TransportFailures.HostRequired(_options.Protocol);
        }

        HttpClientHandler handler = new();
        // Same resolution order as TcpTransport: an injected certificate wins, otherwise the configured
        // thumbprint is looked up in the store. The store half did nothing until the factory started supplying
        // one, which is why a client-cert thumbprint chosen in the UI presented no certificate at all.
        X509Certificate2? clientCert = ClientCertificate ?? _certs?.Find(_options.ClientCertificateId);
        if (clientCert is not null)
        {
            handler.ClientCertificates.Add(clientCert);
        }

        if (_options.Encrypted && !_options.ValidateServerCertificate)
        {
            handler.ServerCertificateCustomValidationCallback = (_, _, _, _) => true;
        }
        else if (_options.Encrypted && !string.IsNullOrWhiteSpace(_options.ExpectedServerThumbprint))
        {
            handler.ServerCertificateCustomValidationCallback = (_, cert, _, _) =>
                ThumbprintPin.Matches(cert, _options.ExpectedServerThumbprint!);
        }

        string url = $"{Scheme}://{_options.Host}:{_options.Port}{Path}";
        Interlocked.Increment(ref _activeConnections);
        return Task.FromResult<ITransportChannel>(
            new HttpClientChannel(new HttpClient(handler), url, MaxMessageBytes, () => Interlocked.Decrement(ref _activeConnections)));
    }

    public async Task ListenAsync(Func<ITransportChannel, CancellationToken, Task> onChannel, CancellationToken ct = default)
    {
        if (_options.Role != TransportRole.Server)
        {
            throw new InvalidOperationException("ListenAsync is only valid for a Server-role endpoint.");
        }

        try
        {
            WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
            // A transport is a library component inside someone else's process; it has no business writing to
            // the host's console. Failures surface through ListeningPort and the channel, as they always did.
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(kestrel =>
            {
                kestrel.Limits.MaxRequestBodySize = MaxMessageBytes;
                Bind(kestrel, listen =>
                {
                    if (_options.Encrypted)
                    {
                        listen.UseHttps(ConfigureHttps);
                    }
                });
            });

            WebApplication host = builder.Build();
            host.Map(Path, app => app.Run(context => HandleRequestAsync(context, onChannel, ct)));
            await host.StartAsync(ct).ConfigureAwait(false);
            if (!TryPublish(host))
            {
                // Disposal got here first and never saw this host, so stopping it falls to the call that
                // started it. Checked after starting rather than before, so a disposed endpoint and one
                // disposed mid-start take the single path, and it is the path the tests drive.
                await StopHostAsync(host).ConfigureAwait(false);
                throw new ObjectDisposedException(nameof(HttpTransport));
            }

            // Port 0 is handed to the OS and read back, so no caller has to pre-allocate a port and race whoever
            // takes it next.
            _listeningPort.TrySetResult(BoundPort(host));
        }
        catch (Exception ex)
        {
            // A bind failure is far more useful reported as itself than as a waiter's timeout.
            _listeningPort.TrySetException(ex);
            throw;
        }

        // Kestrel serves on its own; this call stays alive until cancelled so it keeps the shape every other
        // transport's ListenAsync has.
        try
        {
            await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            /* shutting down */
        }
    }

    public async ValueTask DisposeAsync()
    {
        WebApplication? host;
        lock (_lifetime)
        {
            _disposed = true;
            host = _host;
            _host = null;
        }

        // Outside the lock, which only ever guards the swap: stopping Kestrel is an await, and a listen racing
        // this one has already been made responsible for the host it started.
        await StopHostAsync(host).ConfigureAwait(false);
        _listeningPort.TrySetCanceled();
    }

    #endregion
}
