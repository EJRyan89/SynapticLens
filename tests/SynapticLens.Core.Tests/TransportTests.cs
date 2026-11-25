using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using NSubstitute;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Core.Tests.Common;

namespace SynapticLens.Core.Tests;

public class TransportTests
{
    #region Non-Public Data Members

    // A peer that is not one of our transports, to see what a listener answers a plain HTTP client. Static and
    // readonly, so nothing is carried from one test to the next.
    private static readonly HttpClient PlainClient = new();

    #endregion

    #region Non-Public Properties/Methods

    private static TransportOptions Client(Protocol protocol, string? host = null, int port = 0)
        => new() { Protocol = protocol, Role = TransportRole.Client, Host = host, Port = port };

    private static async Task<byte[]> ReadOnce(ITransportChannel ch, CancellationToken ct)
    {
        byte[] buffer = new byte[4096];
        int n = await ch.ReceiveAsync(buffer, ct);
        return buffer[..n];
    }

    /// <summary>
    /// Reads until the channel reports 0 through a deliberately small buffer, so a body larger than the buffer
    /// can only arrive whole by being read across several calls.
    /// </summary>
    private static async Task<byte[]> ReadToEnd(ITransportChannel ch, CancellationToken ct)
    {
        using MemoryStream body = new();
        byte[] buffer = new byte[4096];
        int n;
        while ((n = await ch.ReceiveAsync(buffer, ct)) > 0)
        {
            body.Write(buffer, 0, n);
        }

        return body.ToArray();
    }

    private static HttpTransport HttpServer(int maxMessageBytes)
        => new(new TransportOptions
        {
            Protocol = Protocol.Http,
            Role = TransportRole.Server,
            Host = "localhost",
            Port = 0,
            HttpPath = "/hl7"
        })
        { MaxMessageBytes = maxMessageBytes };

    private static HttpTransport HttpClientTo(int port, int maxMessageBytes)
        => new(new TransportOptions
        {
            Protocol = Protocol.Http,
            Role = TransportRole.Client,
            Host = "127.0.0.1", // an assigned port binds IPv4 loopback only
            Port = port,
            HttpPath = "/hl7"
        })
        { MaxMessageBytes = maxMessageBytes };

    /// <summary>
    /// One exchange against an encrypted listener that requires a client certificate pinned to
    /// <paramref name="expectedClientThumbprint"/>, with the client presenting <paramref name="presented"/>.
    /// Returns the reply, or what the refusal threw — refusal has two correct shapes (an aborted handshake, or a
    /// connection dropped straight after it), so neither is asserted here.
    /// </summary>
    private static async Task<(string? Reply, Exception? Failure)> ExchangeOverMutualTls(
        Protocol protocol,
        X509Certificate2 serverCert,
        string expectedClientThumbprint,
        X509Certificate2 presented,
        CancellationToken ct)
    {
        TransportOptions serverOptions = new()
        {
            Protocol = protocol,
            Role = TransportRole.Server,
            Host = protocol == Protocol.Http ? "localhost" : null,
            Port = 0,
            HttpPath = "/hl7",
            Encrypted = true,
            RequireClientCert = true,
            ExpectedClientThumbprint = expectedClientThumbprint
        };
        TransportOptions ClientOptions(int port)
            => new()
            {
                Protocol = protocol,
                Role = TransportRole.Client,
                // An assigned port binds IPv4 loopback alone on HTTP; see the HTTP mTLS pair above.
                Host = "127.0.0.1",
                Port = port,
                HttpPath = "/hl7",
                Encrypted = true,
                ValidateServerCertificate = false
            };

        await using ITransportEndpoint server = protocol == Protocol.Http
            ? new HttpTransport(serverOptions) { ServerCertificate = serverCert }
            : new TcpTransport(serverOptions) { ServerCertificate = serverCert };
        _ = server.ListenAsync(async (ch, token) =>
        {
            await ReadOnce(ch, token);
            await ch.SendAsync(Encoding.ASCII.GetBytes("PINNED-ACK"), token);
        }, ct);

        int port = await server.ListeningPort.WaitAsync(ct);
        await using ITransportEndpoint client = protocol == Protocol.Http
            ? new HttpTransport(ClientOptions(port)) { ClientCertificate = presented }
            : new TcpTransport(ClientOptions(port)) { ClientCertificate = presented };

        try
        {
            await using ITransportChannel channel = await client.OpenAsync(ct);
            await channel.SendAsync(Encoding.ASCII.GetBytes("PINNED"), ct);
            return (Encoding.ASCII.GetString(await ReadOnce(channel, ct)), null);
        }
        catch (Exception ex)
        {
            return (null, ex);
        }
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    // Runs with both an IP literal and a DNS host name, proving the client resolves either.
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    public async Task TcpPlainClientToServerRoundtrip(string host)
    {
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
        TaskCompletionSource<byte[]> received = new();

        await using TcpTransport server = new(new TransportOptions { Protocol = Protocol.Tcp, Role = TransportRole.Server, Port = 0 });
        // Discarded rather than held: the listener runs for the lifetime of the test and is torn down by the
        // transport's DisposeAsync, so there is nothing to await. A named local implied otherwise.
        _ = server.ListenAsync(async (ch, ct) =>
        {
            byte[] msg = await ReadOnce(ch, ct);
            received.TrySetResult(msg);
            await ch.SendAsync(Encoding.ASCII.GetBytes("ACK"), ct); // echo back
        }, cts.Token);

        int port = await server.ListeningPort.WaitAsync(cts.Token);
        await using TcpTransport client = new(new TransportOptions { Protocol = Protocol.Tcp, Role = TransportRole.Client, Host = host, Port = port });
        await using ITransportChannel clientCh = await client.OpenAsync(cts.Token);
        await clientCh.SendAsync(Encoding.ASCII.GetBytes("HELLO"), cts.Token);

        byte[] got = await received.Task.WaitAsync(cts.Token);
        Assert.Equal("HELLO", Encoding.ASCII.GetString(got));

        byte[] ack = await ReadOnce(clientCh, cts.Token);
        Assert.Equal("ACK", Encoding.ASCII.GetString(ack));
    }

    [Fact]
    public async Task TcpTlsRoundtripWithSelfSignedCert()
    {
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(15));
        using X509Certificate2 cert = NetFixtures.SelfSigned();
        TaskCompletionSource<byte[]> received = new();

        await using TcpTransport server = new(new TransportOptions
        {
            Protocol = Protocol.Tcp,
            Role = TransportRole.Server,
            Port = 0,
            Encrypted = true
        })
        { ServerCertificate = cert };
        _ = server.ListenAsync(async (ch, ct) =>
        {
            byte[] msg = await ReadOnce(ch, ct);
            received.TrySetResult(msg);
        }, cts.Token);

        int port = await server.ListeningPort.WaitAsync(cts.Token);
        await using TcpTransport client = new(new TransportOptions
        {
            Protocol = Protocol.Tcp,
            Role = TransportRole.Client,
            Host = "127.0.0.1",
            Port = port,
            Encrypted = true,
            ValidateServerCertificate = false // accept self-signed
        });
        await using ITransportChannel clientCh = await client.OpenAsync(cts.Token);
        await clientCh.SendAsync(Encoding.ASCII.GetBytes("SECURE"), cts.Token);

        byte[] got = await received.Task.WaitAsync(cts.Token);
        Assert.Equal("SECURE", Encoding.ASCII.GetString(got));
    }

    /// <summary>
    /// A server built through <see cref="TransportFactory"/> resolves its certificate from the store by
    /// thumbprint — the path the UI actually uses.
    /// </summary>
    /// <remarks>
    /// The other TLS tests here hand the transport a certificate *object*, which is why none of them noticed
    /// that nothing passed a <see cref="ICertificateSource"/> to the factory: an encrypted server built the way
    /// production builds one threw "requires a server certificate" whichever certificate had been selected.
    /// This is the test that fails when that regresses. The store is substituted, so no OS store is read.
    /// </remarks>
    [Fact]
    public async Task EncryptedServerFromTheFactoryResolvesItsCertificateByThumbprint()
    {
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(15));
        using X509Certificate2 cert = NetFixtures.SelfSigned();
        // An interface substitute, so nothing about a concrete store's constructor is involved and no OS store
        // is opened.
        ICertificateSource store = Substitute.For<ICertificateSource>();
        store.Find(cert.Thumbprint).Returns(cert);
        TaskCompletionSource<byte[]> received = new();

        TransportOptions serverOpts = new()
        {
            Protocol = Protocol.Tcp,
            Role = TransportRole.Server,
            Port = 0,
            Encrypted = true,
            ServerCertificateId = cert.Thumbprint
        };
        await using ITransportEndpoint server = TransportFactory.Create(serverOpts, store);
        _ = server.ListenAsync(async (ch, ct) => received.TrySetResult(await ReadOnce(ch, ct)), cts.Token);

        int port = await server.ListeningPort.WaitAsync(cts.Token);
        await using ITransportEndpoint client = TransportFactory.Create(
            new TransportOptions
            {
                Protocol = Protocol.Tcp,
                Role = TransportRole.Client,
                Host = "127.0.0.1",
                Port = port,
                Encrypted = true,
                ValidateServerCertificate = false
            },
            store);
        await using ITransportChannel clientCh = await client.OpenAsync(cts.Token);
        await clientCh.SendAsync(Encoding.ASCII.GetBytes("BYTHUMBPRINT"), cts.Token);

        Assert.Equal("BYTHUMBPRINT", Encoding.ASCII.GetString(await received.Task.WaitAsync(cts.Token)));
    }

    /// <summary>
    /// A client pinning the server's thumbprint accepts the certificate it named, and rejects any other.
    /// </summary>
    /// <remarks>
    /// The pin had no test at all before this: nothing set <c>ValidateServerCertificate</c> true together with a
    /// thumbprint, so the branch that compares them ran nowhere. It was found while splitting
    /// <c>ServerCertThumbprint</c> into <c>ServerCertificateId</c> and <c>ExpectedServerThumbprint</c> — one
    /// field had been selecting the server's certificate in Server role and pinning the peer's in Client role,
    /// which coincide only because a store's lookup key is the certificate's identity.
    /// <para>
    /// **The pair is the assertion, and neither case proves much alone.** The accepting case is the stronger
    /// half: the certificate is self-signed, so with validation on only the pin can let it through. The
    /// rejecting case would pass against an implementation with no pin at all, since a self-signed certificate
    /// fails on chain errors anyway. What isolates the pin is that the two runs differ *only* in the thumbprint
    /// given and reach opposite outcomes.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TcpTlsClientPinsTheServerThumbprintItWasGiven(bool pinTheRightCertificate)
    {
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(15));
        using X509Certificate2 serverCert = NetFixtures.SelfSigned();
        using X509Certificate2 otherCert = NetFixtures.SelfSigned("somebody-else");

        await using TcpTransport server = new(new TransportOptions
        {
            Protocol = Protocol.Tcp,
            Role = TransportRole.Server,
            Port = 0,
            Encrypted = true
        })
        { ServerCertificate = serverCert };
        _ = server.ListenAsync(ReadOnce, cts.Token);

        int port = await server.ListeningPort.WaitAsync(cts.Token);
        await using TcpTransport client = new(new TransportOptions
        {
            Protocol = Protocol.Tcp,
            Role = TransportRole.Client,
            Host = "127.0.0.1",
            Port = port,
            Encrypted = true,
            ValidateServerCertificate = true,
            ExpectedServerThumbprint = pinTheRightCertificate ? serverCert.Thumbprint : otherCert.Thumbprint
        });

        if (pinTheRightCertificate)
        {
            // The pin is what makes this succeed: the certificate is self-signed, so an unpinned client with
            // validation on would reject it on chain errors.
            await using ITransportChannel channel = await client.OpenAsync(cts.Token);
            await channel.SendAsync(Encoding.ASCII.GetBytes("PINNED"), cts.Token);
        }
        else
        {
            await Assert.ThrowsAnyAsync<Exception>(async () =>
            {
                await using ITransportChannel channel = await client.OpenAsync(cts.Token);
            });
        }
    }

    /// <summary>
    /// Mutual TLS: the server demands a client certificate and the client presents one.
    /// </summary>
    /// <remarks>
    /// The client cert is handed over through <c>TcpTransport.ClientCertificate</c> rather than a thumbprint,
    /// because the thumbprint path resolves against the machine certificate store — which a test must not read
    /// or write. That property is the seam for exactly this, and until now nothing used it.
    /// </remarks>
    [Fact]
    public async Task TcpMutualTlsRoundtripWhenTheClientPresentsItsCertificate()
    {
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(15));
        using X509Certificate2 serverCert = NetFixtures.SelfSigned();
        using X509Certificate2 clientCert = NetFixtures.SelfSigned("mtls-client");
        TaskCompletionSource<byte[]> received = new();

        await using TcpTransport server = new(new TransportOptions
        {
            Protocol = Protocol.Tcp,
            Role = TransportRole.Server,
            Port = 0,
            Encrypted = true,
            RequireClientCert = true
        })
        { ServerCertificate = serverCert };
        _ = server.ListenAsync(async (ch, ct) =>
        {
            byte[] msg = await ReadOnce(ch, ct);
            received.TrySetResult(msg);
            await ch.SendAsync(Encoding.ASCII.GetBytes("ACK"), ct);
        }, cts.Token);

        int port = await server.ListeningPort.WaitAsync(cts.Token);
        await using TcpTransport client = new(new TransportOptions
        {
            Protocol = Protocol.Tcp,
            Role = TransportRole.Client,
            Host = "127.0.0.1",
            Port = port,
            Encrypted = true,
            ValidateServerCertificate = false // accept self-signed
        })
        { ClientCertificate = clientCert };

        await using ITransportChannel clientCh = await client.OpenAsync(cts.Token);
        await clientCh.SendAsync(Encoding.ASCII.GetBytes("SECURE"), cts.Token);

        byte[] got = await received.Task.WaitAsync(cts.Token);
        Assert.Equal("SECURE", Encoding.ASCII.GetString(got));
        Assert.Equal("ACK", Encoding.ASCII.GetString(await ReadOnce(clientCh, cts.Token)));
    }

    /// <summary>
    /// The other half of the contract: with <c>RequireClientCert</c> set, a client offering none gets nowhere.
    /// </summary>
    /// <remarks>
    /// Without this, the round-trip test above would pass just as happily if <c>RequireClientCert</c> were
    /// ignored entirely — it only proves a handshake that carries a certificate succeeds, never that one
    /// lacking it fails.
    /// </remarks>
    [Fact]
    public async Task TcpMutualTlsRefusesAClientThatPresentsNoCertificate()
    {
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(15));
        using X509Certificate2 serverCert = NetFixtures.SelfSigned();

        await using TcpTransport server = new(new TransportOptions
        {
            Protocol = Protocol.Tcp,
            Role = TransportRole.Server,
            Port = 0,
            Encrypted = true,
            RequireClientCert = true
        })
        { ServerCertificate = serverCert };
        _ = server.ListenAsync(async (ch, ct) =>
        {
            await ReadOnce(ch, ct);
            await ch.SendAsync(Encoding.ASCII.GetBytes("ACK"), ct);
        }, cts.Token);

        int port = await server.ListeningPort.WaitAsync(cts.Token);
        // Same client as the passing test, minus the certificate. Nothing else differs.
        await using TcpTransport client = new(new TransportOptions
        {
            Protocol = Protocol.Tcp,
            Role = TransportRole.Client,
            Host = "127.0.0.1",
            Port = port,
            Encrypted = true,
            ValidateServerCertificate = false
        });

        // Caught rather than asserted with ThrowsAny because refusal has two shapes and both are correct: the
        // server may abort the handshake (an exception here) or drop the connection straight after it (a clean
        // zero-byte read). What must not happen is the ACK coming back.
        string? reply = null;
        Exception? failure = null;
        try
        {
            await using ITransportChannel clientCh = await client.OpenAsync(cts.Token);
            await clientCh.SendAsync(Encoding.ASCII.GetBytes("SECURE"), cts.Token);
            reply = Encoding.ASCII.GetString(await ReadOnce(clientCh, cts.Token));
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        // A cancellation would mean the exchange merely hung until the token fired, which would let this test
        // pass without the server having refused anything.
        Assert.False(failure is OperationCanceledException, $"the exchange timed out rather than being refused: {failure}");
        Assert.NotEqual("ACK", reply);
    }

    /// <summary>
    /// A peer that fails its TLS handshake is dropped on its own, and the listener carries on serving the next.
    /// </summary>
    /// <remarks>
    /// The other half of the certificate being resolved at bind: a failure that belongs to the <i>listener</i> is
    /// its start's to report, but one that belongs to a single <i>connection</i> — here a peer speaking plain text
    /// at a TLS port — is right to swallow. Widening what the bind reports must not turn one bad peer into a
    /// listener that stops accepting. Dialled with a bare <see cref="TcpClient"/>, because this repo's own client
    /// always completes a handshake and so cannot send the garbage this needs.
    /// </remarks>
    [Fact]
    public async Task ATcpPeerThatFailsTheHandshakeIsDroppedAndTheListenerServesTheNext()
    {
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(15));
        using X509Certificate2 serverCert = NetFixtures.SelfSigned();
        TaskCompletionSource<byte[]> received = new();
        int channels = 0;

        await using TcpTransport server = new(new TransportOptions
        {
            Protocol = Protocol.Tcp,
            Role = TransportRole.Server,
            Port = 0,
            Encrypted = true
        })
        { ServerCertificate = serverCert };
        _ = server.ListenAsync(async (ch, ct) =>
        {
            Interlocked.Increment(ref channels);
            received.TrySetResult(await ReadOnce(ch, ct));
        }, cts.Token);

        int port = await server.ListeningPort.WaitAsync(cts.Token);
        using (TcpClient peer = new())
        {
            await peer.ConnectAsync(IPAddress.Loopback, port, cts.Token);
            NetworkStream plain = peer.GetStream();
            await plain.WriteAsync(Encoding.ASCII.GetBytes("NOT A TLS HELLO\r\n"), cts.Token);

            // Read until the server hangs up, so the next dial provably follows a handshake that already failed.
            byte[] discard = new byte[256];
            try
            {
                int read;
                do
                {
                    read = await plain.ReadAsync(discard, cts.Token);
                }
                while (read > 0);
            }
            catch (IOException)
            {
                /* a reset rather than a clean close is the same answer: the server dropped this peer */
            }
        }

        await using TcpTransport client = new(new TransportOptions
        {
            Protocol = Protocol.Tcp,
            Role = TransportRole.Client,
            Host = "127.0.0.1",
            Port = port,
            Encrypted = true,
            ValidateServerCertificate = false
        });
        await using ITransportChannel clientCh = await client.OpenAsync(cts.Token);
        await clientCh.SendAsync(Encoding.ASCII.GetBytes("AFTER"), cts.Token);

        Assert.Equal("AFTER", Encoding.ASCII.GetString(await received.Task.WaitAsync(cts.Token)));
        Assert.Equal(1, channels);
    }

    // Runs with both an IP literal and a DNS host name, proving the client resolves either.
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    public async Task UdpDatagramRoundtrip(string host)
    {
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
        TaskCompletionSource<byte[]> received = new();

        await using UdpTransport server = new(new TransportOptions { Protocol = Protocol.Udp, Role = TransportRole.Server, Port = 0 });
        _ = server.ListenAsync(async (ch, ct) =>
        {
            byte[] msg = await ReadOnce(ch, ct);
            received.TrySetResult(msg);
        }, cts.Token);

        // Awaited rather than slept for: a fixed delay is a guess about how busy the machine is, and this test
        // timed out on that guess 1 run in 30 under load.
        int port = await server.ListeningPort.WaitAsync(cts.Token);
        await using UdpTransport client = new(new TransportOptions { Protocol = Protocol.Udp, Role = TransportRole.Client, Host = host, Port = port });
        await using ITransportChannel clientCh = await client.OpenAsync(cts.Token);
        await clientCh.SendAsync(Encoding.ASCII.GetBytes("DGRAM"), cts.Token);

        byte[] got = await received.Task.WaitAsync(cts.Token);
        Assert.Equal("DGRAM", Encoding.ASCII.GetString(got));
    }

    [Fact]
    public async Task HttpPostBodyAndResponseRoundtrip()
    {
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
        TaskCompletionSource<byte[]> received = new();

        await using HttpTransport server = new(new TransportOptions
        {
            Protocol = Protocol.Http,
            Role = TransportRole.Server,
            Host = "localhost",
            Port = 0,
            HttpPath = "/hl7"
        });
        _ = server.ListenAsync(async (ch, ct) =>
        {
            byte[] body = await ReadOnce(ch, ct);
            received.TrySetResult(body);
            await ch.SendAsync(Encoding.ASCII.GetBytes("HTTP-ACK"), ct);
        }, cts.Token);

        // Port 0, like every other transport: Kestrel reports what it bound, so nothing is pre-allocated.
        int port = await server.ListeningPort.WaitAsync(cts.Token);
        await using HttpTransport client = new(new TransportOptions
        {
            Protocol = Protocol.Http,
            Role = TransportRole.Client,
            Host = "127.0.0.1", // see the note on the mTLS clients below: assigned port ⇒ IPv4 loopback only
            Port = port,
            HttpPath = "/hl7"
        });
        await using ITransportChannel clientCh = await client.OpenAsync(cts.Token);
        await clientCh.SendAsync(Encoding.ASCII.GetBytes("POSTED"), cts.Token);

        byte[] got = await received.Task.WaitAsync(cts.Token);
        Assert.Equal("POSTED", Encoding.ASCII.GetString(got));

        byte[] ack = await ReadOnce(clientCh, cts.Token);
        Assert.Equal("HTTP-ACK", Encoding.ASCII.GetString(ack));
    }

    [Fact]
    public async Task HttpDeliversBodiesLargerThanTheReadBufferAcrossReads()
    {
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
        TaskCompletionSource<byte[]> received = new();
        byte[] request = new byte[100 * 1024];
        Random.Shared.NextBytes(request);
        byte[] reply = new byte[100 * 1024];
        Random.Shared.NextBytes(reply);

        await using HttpTransport server = HttpServer(16 * 1024 * 1024);
        _ = server.ListenAsync(async (ch, ct) =>
        {
            received.TrySetResult(await ReadToEnd(ch, ct));
            await ch.SendAsync(reply, ct);
        }, cts.Token);
        int port = await server.ListeningPort.WaitAsync(cts.Token);
        await using HttpTransport client = HttpClientTo(port, 16 * 1024 * 1024);
        await using ITransportChannel clientCh = await client.OpenAsync(cts.Token);

        await clientCh.SendAsync(request, cts.Token);

        Assert.Equal(request, await received.Task.WaitAsync(cts.Token));
        Assert.Equal(reply, await ReadToEnd(clientCh, cts.Token));
    }

    [Fact]
    public async Task HttpServerAdmitsABodyOfExactlyTheBound()
    {
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
        TaskCompletionSource<byte[]> received = new();
        byte[] request = new byte[1024];
        Random.Shared.NextBytes(request);

        await using HttpTransport server = HttpServer(1024);
        _ = server.ListenAsync(async (ch, ct) =>
        {
            received.TrySetResult(await ReadToEnd(ch, ct));
            await ch.SendAsync(Encoding.ASCII.GetBytes("OK"), ct);
        }, cts.Token);
        int port = await server.ListeningPort.WaitAsync(cts.Token);
        await using HttpTransport client = HttpClientTo(port, 16 * 1024 * 1024);
        await using ITransportChannel clientCh = await client.OpenAsync(cts.Token);

        await clientCh.SendAsync(request, cts.Token);

        Assert.Equal(request, await received.Task.WaitAsync(cts.Token));
        Assert.Equal("OK", Encoding.ASCII.GetString(await ReadToEnd(clientCh, cts.Token)));
    }

    [Fact]
    public async Task HttpServerRefusesABodyOverTheBoundWith413AndNamesIt()
    {
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
        TaskCompletionSource<TransportFailureException> refused = new();

        await using HttpTransport server = HttpServer(1024);
        _ = server.ListenAsync(async (ch, ct) =>
        {
            try
            {
                await ReadToEnd(ch, ct);
            }
            catch (TransportFailureException ex)
            {
                refused.TrySetResult(ex);
                throw;
            }
        }, cts.Token);
        int port = await server.ListeningPort.WaitAsync(cts.Token);
        using ByteArrayContent content = new(new byte[2048]);

        using HttpResponseMessage response = await PlainClient.PostAsync($"http://127.0.0.1:{port}/hl7", content, cts.Token);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        TransportFailureException failure = await refused.Task.WaitAsync(cts.Token);
        Assert.Equal("MessageTooLarge", failure.Kind);
        Assert.Equal(new Dictionary<string, string> { ["maxBytes"] = "1024" }, failure.Parameters);
    }

    [Fact]
    public async Task HttpClientRefusesAResponseOverTheBoundAndNamesIt()
    {
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));

        await using HttpTransport server = HttpServer(16 * 1024 * 1024);
        _ = server.ListenAsync(async (ch, ct) =>
        {
            await ReadToEnd(ch, ct);
            await ch.SendAsync(new byte[2048], ct);
        }, cts.Token);
        int port = await server.ListeningPort.WaitAsync(cts.Token);
        await using HttpTransport client = HttpClientTo(port, 1024);
        await using ITransportChannel clientCh = await client.OpenAsync(cts.Token);

        TransportFailureException failure = await Assert.ThrowsAsync<TransportFailureException>(
            async () => await clientCh.SendAsync(Encoding.ASCII.GetBytes("PING"), cts.Token));

        Assert.Equal("MessageTooLarge", failure.Kind);
        Assert.Equal(new Dictionary<string, string> { ["maxBytes"] = "1024" }, failure.Parameters);
    }

    /// <summary>
    /// Mutual TLS over HTTP: the server demands a client certificate and the client presents one.
    /// </summary>
    /// <remarks>
    /// None of this was reachable on <c>HttpListener</c>, which cannot be given a certificate by the
    /// application and has no way to demand one — <c>RequireClientCert</c> was accepted and ignored on this
    /// transport. The pair below mirrors the TCP pair exactly, deliberately: the two transports offer the same
    /// options and should be shown to honour them the same way.
    /// </remarks>
    [Fact]
    public async Task HttpMutualTlsRoundtripWhenTheClientPresentsItsCertificate()
    {
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(20));
        using X509Certificate2 serverCert = NetFixtures.SelfSigned();
        using X509Certificate2 clientCert = NetFixtures.SelfSigned("mtls-http-client");
        TaskCompletionSource<byte[]> received = new();

        await using HttpTransport server = new(new TransportOptions
        {
            Protocol = Protocol.Http,
            Role = TransportRole.Server,
            Host = "localhost",
            Port = 0,
            HttpPath = "/hl7",
            Encrypted = true,
            RequireClientCert = true
        })
        { ServerCertificate = serverCert };
        _ = server.ListenAsync(async (ch, ct) =>
        {
            received.TrySetResult(await ReadOnce(ch, ct));
            await ch.SendAsync(Encoding.ASCII.GetBytes("HTTPS-ACK"), ct);
        }, cts.Token);

        int port = await server.ListeningPort.WaitAsync(cts.Token);
        await using HttpTransport client = new(new TransportOptions
        {
            Protocol = Protocol.Http,
            Role = TransportRole.Client,
            // 127.0.0.1, not "localhost": the server asked for an assigned port, and Kestrel refuses dynamic
            // binding on localhost (it would need two sockets and give two different numbers), so it bound IPv4
            // loopback alone. Dialling "localhost" here would resolve ::1 first and stall before falling
            // back. A caller given a port programmatically connects to the address it was given.
            Host = "127.0.0.1",
            Port = port,
            HttpPath = "/hl7",
            Encrypted = true,
            ValidateServerCertificate = false // accept self-signed
        })
        { ClientCertificate = clientCert };

        await using ITransportChannel clientCh = await client.OpenAsync(cts.Token);
        await clientCh.SendAsync(Encoding.ASCII.GetBytes("SECURE-POST"), cts.Token);

        Assert.Equal("SECURE-POST", Encoding.ASCII.GetString(await received.Task.WaitAsync(cts.Token)));
        Assert.Equal("HTTPS-ACK", Encoding.ASCII.GetString(await ReadOnce(clientCh, cts.Token)));
    }

    /// <summary>
    /// The other half: with <c>RequireClientCert</c> set, an HTTPS client offering none gets nowhere.
    /// </summary>
    [Fact]
    public async Task HttpMutualTlsRefusesAClientThatPresentsNoCertificate()
    {
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(20));
        using X509Certificate2 serverCert = NetFixtures.SelfSigned();

        await using HttpTransport server = new(new TransportOptions
        {
            Protocol = Protocol.Http,
            Role = TransportRole.Server,
            Host = "localhost",
            Port = 0,
            HttpPath = "/hl7",
            Encrypted = true,
            RequireClientCert = true
        })
        { ServerCertificate = serverCert };
        _ = server.ListenAsync(async (ch, ct) =>
        {
            await ReadOnce(ch, ct);
            await ch.SendAsync(Encoding.ASCII.GetBytes("HTTPS-ACK"), ct);
        }, cts.Token);

        int port = await server.ListeningPort.WaitAsync(cts.Token);
        // The passing client above, minus the certificate. Nothing else differs.
        await using HttpTransport client = new(new TransportOptions
        {
            Protocol = Protocol.Http,
            Role = TransportRole.Client,
            // 127.0.0.1, not "localhost": the server asked for an assigned port, and Kestrel refuses dynamic
            // binding on localhost (it would need two sockets and give two different numbers), so it bound IPv4
            // loopback alone. Dialling "localhost" here would resolve ::1 first and stall before falling
            // back. A caller given a port programmatically connects to the address it was given.
            Host = "127.0.0.1",
            Port = port,
            HttpPath = "/hl7",
            Encrypted = true,
            ValidateServerCertificate = false
        });

        string? reply = null;
        Exception? failure = null;
        try
        {
            await using ITransportChannel clientCh = await client.OpenAsync(cts.Token);
            await clientCh.SendAsync(Encoding.ASCII.GetBytes("SECURE-POST"), cts.Token);
            reply = Encoding.ASCII.GetString(await ReadOnce(clientCh, cts.Token));
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        // As with the TCP refusal: a cancellation would mean the exchange hung until the token fired, which
        // would let this pass without the server having refused anything.
        Assert.False(failure is OperationCanceledException, $"the exchange timed out rather than being refused: {failure}");
        Assert.NotEqual("HTTPS-ACK", reply);
    }


    /// <summary>
    /// With a client certificate pinned, a listener accepts that certificate and refuses any other — on both
    /// transports that take one.
    /// </summary>
    /// <remarks>
    /// Without a pin, "require a client certificate" means one must be presented, not whose: the pair above passes
    /// for any self-signed certificate at all. The pin is what makes it say who, the same way
    /// <c>ExpectedServerThumbprint</c> does for the other end. The refused case presents a valid certificate of the
    /// wrong identity rather than none, because none is already refused without a pin and would prove nothing here.
    /// </remarks>
    [Theory]
    [InlineData(Protocol.Tcp, true)]
    [InlineData(Protocol.Tcp, false)]
    [InlineData(Protocol.Http, true)]
    [InlineData(Protocol.Http, false)]
    public async Task APinnedClientCertificateIsTheOnlyOneAccepted(Protocol protocol, bool presentThePinnedOne)
    {
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(20));
        using X509Certificate2 serverCert = NetFixtures.SelfSigned();
        using X509Certificate2 pinned = NetFixtures.SelfSigned("pinned-client");
        using X509Certificate2 other = NetFixtures.SelfSigned("other-client");

        (string? reply, Exception? failure) = await ExchangeOverMutualTls(
            protocol,
            serverCert,
            expectedClientThumbprint: pinned.Thumbprint.ToLowerInvariant().Insert(4, " "),
            presented: presentThePinnedOne ? pinned : other,
            cts.Token);

        if (presentThePinnedOne)
        {
            Assert.Equal("PINNED-ACK", reply);
        }
        else
        {
            Assert.False(failure is OperationCanceledException, $"the exchange timed out rather than being refused: {failure}");
            Assert.NotEqual("PINNED-ACK", reply);
        }
    }

    /// <summary>
    /// A dial that fails every attempt is named, with the host and port the sentence needs, and keeps what the
    /// last attempt reported.
    /// </summary>
    /// <remarks>
    /// Real sockets, so this sits out the whole backoff sequence — the price of proving the name on the path an
    /// operator actually hits rather than on a substitute. Port 9 is the discard service, which nothing on a
    /// development machine or a runner listens on; a port bound and released to find a free one would be free for
    /// anything else to take before the dial, which <c>ListeningPortTests</c> forbids.
    /// </remarks>
    [Fact]
    public async Task ADialThatNeverConnectsIsNamedConnectFailed()
    {
        await using TcpTransport client = new(Client(Protocol.Tcp, "127.0.0.1", 9));

        TransportFailureException failure = await Assert.ThrowsAsync<TransportFailureException>(
            () => client.OpenAsync().WaitAsync(TimeSpan.FromSeconds(30)));

        Assert.Equal("ConnectFailed", failure.Kind);
        Assert.Equal(new Dictionary<string, string> { ["host"] = "127.0.0.1", ["port"] = "9" }, failure.Parameters);
        Assert.IsType<SocketException>(failure.InnerException);
    }

    [Fact]
    public async Task ATcpClientWithNoHostIsNamedHostRequired()
    {
        await using TcpTransport client = new(Client(Protocol.Tcp));

        TransportFailureException failure = await Assert.ThrowsAsync<TransportFailureException>(() => client.OpenAsync());

        Assert.Equal("HostRequired", failure.Kind);
        Assert.Equal(new Dictionary<string, string> { ["protocol"] = "TCP" }, failure.Parameters);
    }

    [Fact]
    public async Task AUdpClientWithNoHostIsNamedHostRequired()
    {
        await using UdpTransport client = new(Client(Protocol.Udp));

        TransportFailureException failure = await Assert.ThrowsAsync<TransportFailureException>(() => client.OpenAsync());

        Assert.Equal("HostRequired", failure.Kind);
        Assert.Equal(new Dictionary<string, string> { ["protocol"] = "UDP" }, failure.Parameters);
    }

    [Fact]
    public async Task AnHttpClientWithNoHostIsNamedHostRequired()
    {
        await using HttpTransport client = new(Client(Protocol.Http));

        TransportFailureException failure = await Assert.ThrowsAsync<TransportFailureException>(() => client.OpenAsync());

        Assert.Equal("HostRequired", failure.Kind);
        Assert.Equal(new Dictionary<string, string> { ["protocol"] = "HTTP" }, failure.Parameters);
    }

    /// <summary>
    /// An encrypted listener with no certificate to present fails its bind, named — on both protocols that
    /// listen for a connection.
    /// </summary>
    /// <remarks>
    /// <see cref="ITransportEndpoint.ListeningPort"/> is asserted as well as the listen, because it is what a
    /// stream's and a receiver's start actually wait on: a listener that bound without a certificate would
    /// complete it, the row would read <c>Listening</c>, and every peer would then be closed without a word.
    /// </remarks>
    [Theory]
    [InlineData(Protocol.Tcp)]
    [InlineData(Protocol.Http)]
    public async Task AnEncryptedListenerWithNoCertificateIsNamedServerCertificateUnavailable(Protocol protocol)
    {
        await using ITransportEndpoint server = TransportFactory.Create(
            new TransportOptions { Protocol = protocol, Role = TransportRole.Server, Port = 0, Encrypted = true },
            certs: null);
        using CancellationTokenSource stop = new();

        Exception thrown = await Assert.ThrowsAnyAsync<Exception>(
            () => server.ListenAsync((_, _) => Task.CompletedTask, stop.Token).WaitAsync(TimeSpan.FromSeconds(30)));
        Exception awaited = await Assert.ThrowsAnyAsync<Exception>(
            () => server.ListeningPort.WaitAsync(TimeSpan.FromSeconds(30)));

        Assert.Equal("ServerCertificateUnavailable", Assert.IsType<TransportFailureException>(thrown).Kind);
        Assert.Equal("ServerCertificateUnavailable", Assert.IsType<TransportFailureException>(awaited).Kind);
    }

    #endregion
}
