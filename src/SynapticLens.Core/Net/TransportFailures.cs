using System.Globalization;
using SynapticLens.Core.Models;

namespace SynapticLens.Core.Net;

/// <summary>
/// The named failures the transports raise, each built in one place so a kind, its parameters and its English
/// sentence cannot drift apart between the three transports that raise the same one.
/// </summary>
/// <remarks>
/// Public for <see cref="PeerClosed"/> alone: a peer's close is seen by whoever reads the connection — a codec
/// waiting for an acknowledgement, a receiver whose receive loop has returned — and those live above Core.
/// Everything else is raised by a transport and stays internal.
/// </remarks>
public static class TransportFailures
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Every attempt to dial <paramref name="host"/>:<paramref name="port"/> failed.
    /// </summary>
    /// <param name="host">The host dialled.</param>
    /// <param name="port">The port dialled.</param>
    /// <param name="last">What the last attempt reported, kept as the inner exception.</param>
    internal static TransportFailureException ConnectFailed(string? host, int port, Exception? last)
        => new(
            TransportFailureKinds.ConnectFailed,
            $"Could not connect to {host}:{port} after retries.",
            new Dictionary<string, string>
            {
                ["host"] = host ?? string.Empty,
                ["port"] = port.ToString(CultureInfo.InvariantCulture),
            },
            last);

    /// <summary>
    /// A Client-role endpoint speaking <paramref name="protocol"/> has no host to dial.
    /// </summary>
    /// <param name="protocol">The endpoint's protocol, named in the sentence.</param>
    internal static TransportFailureException HostRequired(Protocol protocol)
    {
        string name = protocol.ToString().ToUpperInvariant();
        return new(
            TransportFailureKinds.HostRequired,
            $"Host is required for a Client-role {name} endpoint.",
            new Dictionary<string, string> { ["protocol"] = name });
    }

    /// <summary>
    /// <paramref name="host"/> names no local address a Server-role endpoint can bind.
    /// </summary>
    /// <param name="host">The host as configured.</param>
    /// <param name="loopbackName">The spelling that means loopback, named in the sentence.</param>
    internal static TransportFailureException HostNotBindable(string host, string loopbackName)
        => new(
            TransportFailureKinds.HostNotBindable,
            $"Host '{host}' cannot be bound by a Server-role endpoint. Use an IP address, '{loopbackName}', "
                + "'+' or '*' for every interface, or leave it empty for loopback.",
            new Dictionary<string, string> { ["host"] = host });

    /// <summary>
    /// An encrypted Server-role endpoint has no certificate to present.
    /// </summary>
    internal static TransportFailureException ServerCertificateUnavailable()
        => new(
            TransportFailureKinds.ServerCertificateUnavailable,
            "Encrypted server transport requires a server certificate (ServerCertificateId).");

    /// <summary>
    /// A Server-role endpoint did not bind within <paramref name="timeout"/>.
    /// </summary>
    /// <param name="timeout">The time allowed.</param>
    /// <param name="inner">The framework's own timeout, kept as the inner exception.</param>
    internal static TransportFailureException BindTimedOut(TimeSpan timeout, TimeoutException inner)
    {
        string seconds = timeout.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
        return new(
            TransportFailureKinds.BindTimedOut,
            $"The endpoint did not bind within {seconds} seconds.",
            new Dictionary<string, string> { ["seconds"] = seconds },
            inner);
    }

    /// <summary>
    /// A message larger than <paramref name="maxBytes"/> was refused.
    /// </summary>
    /// <param name="maxBytes">The bound, named in the sentence.</param>
    /// <param name="inner">The framework's own limit failure, kept as the inner exception.</param>
    internal static TransportFailureException MessageTooLarge(int maxBytes, Exception inner)
    {
        string bytes = maxBytes.ToString(CultureInfo.InvariantCulture);
        return new(
            TransportFailureKinds.MessageTooLarge,
            $"A message larger than {bytes} bytes was refused.",
            new Dictionary<string, string> { ["maxBytes"] = bytes },
            inner);
    }

    /// <summary>
    /// An endpoint speaking <paramref name="protocol"/> was configured as encrypted, which that protocol cannot be.
    /// </summary>
    /// <param name="protocol">The endpoint's protocol, named in the sentence.</param>
    internal static TransportFailureException EncryptionUnsupported(Protocol protocol)
    {
        string name = protocol.ToString().ToUpperInvariant();
        return new(
            TransportFailureKinds.EncryptionUnsupported,
            $"A {name} endpoint cannot be encrypted. Encryption is TLS over TCP or HTTPS over HTTP.",
            new Dictionary<string, string> { ["protocol"] = name });
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// The peer at <paramref name="remote"/> closed the connection while this side still needed it.
    /// </summary>
    /// <param name="remote">The channel's description of its peer, as <c>ITransportChannel.RemoteDescription</c> gives it.</param>
    public static TransportFailureException PeerClosed(string remote)
        => new(
            TransportFailureKinds.PeerClosed,
            $"{remote} closed the connection.",
            new Dictionary<string, string> { ["remote"] = remote });

    #endregion
}
