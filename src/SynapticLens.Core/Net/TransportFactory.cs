using SynapticLens.Core.Models;

namespace SynapticLens.Core.Net;

/// <summary>
/// Creates the <see cref="ITransportEndpoint"/> for a transport configuration — the default used
/// wherever transport creation is injectable. Mirrors the codec factory (<c>Hl7Codecs.For</c>).
/// </summary>
public static class TransportFactory
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Builds the endpoint for <paramref name="options"/>: UDP, HTTP, or (default) TCP.
    /// </summary>
    /// <param name="options">
    /// The transport configuration.
    /// </param>
    /// <param name="certs">
    /// Where a certificate thumbprint is resolved, or <c>null</c> for a caller that will never configure TLS.
    /// <para>
    /// **Deliberately has no default.** A default is what every caller takes — and then nothing resolves a
    /// thumbprint, an encrypted server throws whichever certificate was chosen in the UI, and an mTLS client
    /// silently presents none. Requiring the argument cannot stop someone passing <c>null</c>, but it does stop them
    /// passing it without noticing, and `null` at a call site is a thing a reviewer can see. There are no
    /// released consumers to keep source-compatible, so the argument is worth more than the convenience.
    /// </para>
    /// </param>
    public static ITransportEndpoint Create(TransportOptions options, ICertificateSource? certs)
        => options.Protocol switch
        {
            Protocol.Udp => new UdpTransport(options),
            Protocol.Http => new HttpTransport(options, certs),
            _ => new TcpTransport(options, certs)
        };

    #endregion
}
