using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SynapticLens.Core.Tests.Common;

internal static class NetFixtures
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Self-signed cert with an exportable, persisted private key usable by SslStream as a server cert.
    /// </summary>
    public static X509Certificate2 SelfSigned(string cn = "localhost")
    {
        using RSA rsa = RSA.Create(2048);
        CertificateRequest request = new($"CN={cn}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using X509Certificate2 ephemeral = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        // Round-trip through PFX so the private key is usable for server auth on Windows.
        byte[] pfx = ephemeral.Export(X509ContentType.Pfx);
        return X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.Exportable);
    }

    /// <summary>
    /// A self-signed certificate as PEM text, optionally with its private key, as a file on disk would hold it.
    /// </summary>
    /// <remarks>
    /// Both halves in one document is the shape <see cref="Net.FileCertificateSource"/>
    /// expects. The key is omitted for the case that matters on its own: a certificate with no private key is
    /// loadable and listable but cannot serve, and reporting that correctly is what stops a handshake failing
    /// later for a reason the picker could have shown.
    /// </remarks>
    public static string SelfSignedPem(string cn = "localhost", bool withPrivateKey = true)
    {
        using X509Certificate2 cert = SelfSigned(cn);
        string pem = cert.ExportCertificatePem();
        if (!withPrivateKey)
        {
            return pem;
        }

        using RSA key = cert.GetRSAPrivateKey()!;
        return pem + Environment.NewLine + key.ExportPkcs8PrivateKeyPem();
    }

    #endregion
}
