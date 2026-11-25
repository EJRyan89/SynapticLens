using System.Security.Cryptography.X509Certificates;

namespace SynapticLens.Core.Net;

/// <summary>
/// Whether a peer's certificate is the one a pin names, for both ends of a connection: a client pinning the server
/// it dials (<c>ExpectedServerThumbprint</c>) and a listener pinning the clients it admits
/// (<c>ExpectedClientThumbprint</c>), on every transport that takes one.
/// </summary>
/// <remarks>
/// One comparison rather than four, because the four were written separately and a pin is only as strict as its
/// loosest copy. A thumbprint is hex, so it is compared without case; a pin pasted from a certificate viewer
/// arrives with spaces between the octets, which are dropped.
/// </remarks>
internal static class ThumbprintPin
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Whether <paramref name="certificate"/> is the one <paramref name="pin"/> names.
    /// </summary>
    /// <param name="certificate">What the peer presented; null when it presented nothing.</param>
    /// <param name="pin">The expected thumbprint, as configured.</param>
    /// <returns>True only for a presented certificate whose thumbprint is the pin.</returns>
    internal static bool Matches(X509Certificate? certificate, string pin)
        => certificate is not null
            // The SHA-1 hash as hex is what X509Certificate2.Thumbprint reports, and it needs no copy of the
            // certificate to read.
            && string.Equals(certificate.GetCertHashString(), Normalise(pin), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a listener configured with <paramref name="options"/> admits a client presenting
    /// <paramref name="certificate"/>: anyone when no certificate is required, anyone presenting one when it is,
    /// and only the pinned one when a pin is set.
    /// </summary>
    /// <param name="options">The listener's configuration.</param>
    /// <param name="certificate">What the client presented; null when it presented nothing.</param>
    /// <returns>True when the client may proceed.</returns>
    internal static bool AdmitsClient(Models.TransportOptions options, X509Certificate? certificate)
    {
        if (!options.RequireClientCert)
        {
            return true;
        }

        return string.IsNullOrWhiteSpace(options.ExpectedClientThumbprint)
            ? certificate is not null
            : Matches(certificate, options.ExpectedClientThumbprint);
    }

    /// <summary>
    /// A pin as configured, without the spaces a certificate viewer puts between octets.
    /// </summary>
    private static string Normalise(string pin)
        => pin.Replace(" ", string.Empty, StringComparison.Ordinal).Trim();

    #endregion

    #region Public Interface

    #endregion
}
