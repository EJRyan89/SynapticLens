using System.IO.Abstractions;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SynapticLens.Core.Net;

/// <summary>
/// Reads certificates from a directory of PEM files, selecting by file name.
/// </summary>
/// <remarks>
/// The source for platforms with no user certificate store worth reading. Each file holds the certificate and
/// its private key, so nothing here takes a password — which matters because <c>TransportOptions</c> is
/// persisted to <c>settings.json</c> in plain text, and a password field would be written to disk in the clear.
/// PKCS#12 would need one and so needs a secret story first.
/// <para>
/// A certificate is selected by <em>file name</em> but still reports its real thumbprint, because the two are
/// different jobs: a server picks which certificate to present, and a client pins the identity it expects to
/// see. Under a store those coincide and one value does both; here they do not.
/// </para>
/// <para>
/// Not used on Windows, and that is load-bearing rather than incidental: a certificate loaded from PEM carries
/// an ephemeral key that Windows <c>SslStream</c> has historically refused without a PKCS#12 round-trip. Making
/// Windows read files would walk into it.
/// </para>
/// </remarks>
public sealed class FileCertificateSource : ICertificateSource
{
    #region Non-Public Data Members

    private const string PemSearchPattern = "*.pem";

    private readonly IFileSystem _fileSystem;

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Reads and parses one PEM file, or null when it is unreadable or not a certificate.
    /// </summary>
    private X509Certificate2? Load(string path)
    {
        try
        {
            string pem = _fileSystem.File.ReadAllText(path);

            // Both arguments are the same text on purpose: the two-argument form scans for the certificate
            // block in the first and the key block in the second, which is how one file carries both. The
            // one-argument form reads only the certificate, so using it would silently produce a certificate
            // with no private key — usable for pinning, useless for serving, and indistinguishable until a
            // handshake fails. A file with no key is a real case, so it is detected rather than thrown at.
            return pem.Contains("PRIVATE KEY", StringComparison.Ordinal)
                ? X509Certificate2.CreateFromPem(pem, pem)
                : X509Certificate2.CreateFromPem(pem);
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            // A malformed or unreadable file is skipped rather than failing the whole directory: one bad file
            // should not hide every good one from the picker. An encrypted private key lands here too, which is
            // correct — nothing supplies a password.
            return null;
        }
    }

    #endregion

    #region Public Interface

    public FileCertificateSource(IFileSystem fileSystem, string directory)
    {
        _fileSystem = fileSystem;
        Location = directory;
    }

    /// <inheritdoc/>
    public CertificateSourceKind Kind
        => CertificateSourceKind.Files;

    /// <inheritdoc/>
    /// <remarks>
    /// Never null for this source: the directory is required, and it is the whole answer to "where would I put
    /// a certificate". Declared non-nullable while the interface allows null, because a store has no path.
    /// </remarks>
    public string Location { get; }

    /// <inheritdoc/>
    /// <remarks>
    /// A directory that is not there yet reports **no certificates**, because that is what it means: nobody has
    /// put one here. It is the state of every fresh install on a platform that reads files, so treating it as a
    /// failure makes the ordinary case look broken — which it did, as a 500 from
    /// <c>GET /api/certificates</c> on any machine without the directory.
    /// <para>
    /// A directory that exists and cannot be *read* is the opposite, and is left to throw. That is the
    /// distinction worth keeping: "nothing is here" and "I could not look" must not collapse into one answer,
    /// and it is unreadability rather than absence that means the second.
    /// </para>
    /// </remarks>
    public IReadOnlyList<CertificateInfo> List()
    {
        if (!_fileSystem.Directory.Exists(Location))
        {
            return [];
        }

        List<CertificateInfo> result = [];
        foreach (string path in _fileSystem.Directory.EnumerateFiles(Location, PemSearchPattern))
        {
            X509Certificate2? cert = Load(path);
            if (cert is not null)
            {
                // The Id is the file name, because that is what Find matches on. Reporting the thumbprint here
                // — as this did until the round-trip test was written — makes every listed certificate
                // unselectable: the caller sends back an Id that names no file.
                result.Add(new CertificateInfo(
                    _fileSystem.Path.GetFileName(path),
                    cert.Thumbprint,
                    cert.Subject,
                    cert.Issuer,
                    cert.NotAfter,
                    cert.HasPrivateKey));
            }
        }

        return result;
    }

    /// <inheritdoc/>
    public X509Certificate2? Find(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return null;
        }

        // Matched against the file name rather than joined onto the directory, so a reference carrying a path
        // separator cannot reach outside the configured directory.
        string wanted = _fileSystem.Path.GetFileName(reference.Trim());
        if (!_fileSystem.Directory.Exists(Location))
        {
            return null;
        }

        foreach (string path in _fileSystem.Directory.EnumerateFiles(Location, PemSearchPattern))
        {
            if (string.Equals(_fileSystem.Path.GetFileName(path), wanted, StringComparison.OrdinalIgnoreCase))
            {
                return Load(path);
            }
        }

        return null;
    }

    #endregion
}
