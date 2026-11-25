namespace SynapticLens.Core.Models;

/// <summary>
/// Wire protocol used by a transport. Protocol-agnostic core; HL7-specific framing is layered on top via codecs.
/// </summary>
public enum Protocol
{
    Tcp,
    Udp,
    Http
}

/// <summary>
/// Whether this end initiates the connection (Client) or accepts connections (Server).
/// Independent of data direction: a Simulator may run as Server, a Receiver as Client.
/// </summary>
public enum TransportRole
{
    Client,
    Server
}

/// <summary>
/// Message framing for stream/datagram transports. HTTP frames via the request/response body.
/// </summary>
public enum Framing
{
    Mllp,
    Raw
}

/// <summary>
/// Transport configuration shared by the Simulator and Receiver. Selects protocol + role plus
/// host/port/url, framing, and encryption (certs referenced by OS-store thumbprint).
/// </summary>
public sealed record TransportOptions
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public Protocol Protocol { get; init; } = Protocol.Tcp;
    public TransportRole Role { get; init; } = TransportRole.Client;

    /// <summary>
    /// Client: the host to dial — a DNS host name or an IP address, resolved when the connection opens. Server: the
    /// address to listen on — empty or <c>localhost</c> for this machine only, <c>+</c> or <c>*</c> for every
    /// interface, or an IP address; a name is not resolved, and anything else is refused.
    /// </summary>
    public string? Host { get; init; }

    /// <summary>
    /// Remote port (Client) or bind port (Server).
    /// </summary>
    public int Port { get; init; }

    /// <summary>
    /// HTTP only, e.g. "/hl7".
    /// </summary>
    public string? HttpPath { get; init; } = "/hl7";

    public Framing Framing { get; init; } = Framing.Mllp;

    /// <summary>
    /// TLS (Tcp) / HTTPS (Http). Udp cannot be encrypted and refuses to start with this set.
    /// </summary>
    public bool Encrypted { get; init; }

    /// <summary>
    /// Server role: which certificate to present, as the certificate source's own identifier.
    /// </summary>
    /// <remarks>
    /// A <see cref="Net.CertificateInfo.Id"/>, not necessarily a thumbprint — it is a thumbprint from the OS store
    /// and a file name from a directory of PEM files. This and <see cref="ExpectedServerThumbprint"/> were one
    /// field, documented as "Server: presented cert. Client: optional pin", which worked only while a store was
    /// the sole source and its lookup key was the certificate's identity.
    /// </remarks>
    public string? ServerCertificateId { get; init; }

    /// <summary>
    /// Client role: the thumbprint the peer's certificate must have, or null to accept any valid chain.
    /// </summary>
    /// <remarks>
    /// A real thumbprint and never a source identifier: it is compared against what the peer presents, so
    /// nothing local resolves it. Holding a file name here would match nothing and reject every peer.
    /// </remarks>
    public string? ExpectedServerThumbprint { get; init; }

    /// <summary>
    /// Client role: which certificate to present for mTLS, as the certificate source's own identifier. Null = none.
    /// </summary>
    public string? ClientCertificateId { get; init; }

    /// <summary>
    /// Server role: refuse a client that presents no certificate.
    /// </summary>
    /// <remarks>
    /// On its own this asks only that <em>a</em> certificate be presented, not whose: any self-signed certificate
    /// passes. <see cref="ExpectedClientThumbprint"/> is what says whose.
    /// </remarks>
    public bool RequireClientCert { get; init; }

    /// <summary>
    /// Server role, with <see cref="RequireClientCert"/>: the thumbprint the client's certificate must have, or null
    /// to accept any certificate the client presents.
    /// </summary>
    /// <remarks>
    /// The listener's counterpart to <see cref="ExpectedServerThumbprint"/>, compared the same way
    /// (<see cref="Net.ThumbprintPin"/>). A pin rather than chain validation because HL7 peers commonly present
    /// self-signed certificates, which no chain would admit. Ignored without <see cref="RequireClientCert"/>, since
    /// a listener that does not ask for a certificate has none to compare.
    /// </remarks>
    public string? ExpectedClientThumbprint { get; init; }

    /// <summary>
    /// Client: default true; disable only for dev/test against self-signed certs.
    /// </summary>
    public bool ValidateServerCertificate { get; init; } = true;

    #endregion
}
