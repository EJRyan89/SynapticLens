using System.Security.Cryptography.X509Certificates;

namespace SynapticLens.Core.Net;

/// <summary>
/// Reads the Windows certificate store (CurrentUser\My), selecting by thumbprint.
/// </summary>
/// <remarks>
/// The behaviour <c>design.md</c> records as deliberate: no in-app certificate files, leveraging the OS trust
/// chain. Its body is unchanged from when this was the only source — the smoke suite's TLS and mTLS flows are
/// the only coverage this path has, so it is kept byte-for-byte rather than tidied while being moved.
/// <para>
/// .NET will open <c>CurrentUser\My</c> on Linux and macOS too, which is exactly why the choice of source is
/// made by platform rather than by asking whether the store opens. On Linux it is a .NET-only file-backed
/// convention that nothing else on the system writes to, so it opens successfully and is permanently empty.
/// </para>
/// </remarks>
public class WindowsCertificateStore : ICertificateSource
{
    #region Non-Public Data Members

    private readonly StoreName _storeName;
    private readonly StoreLocation _storeLocation;

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public WindowsCertificateStore(StoreName storeName = StoreName.My, StoreLocation storeLocation = StoreLocation.CurrentUser)
    {
        _storeName = storeName;
        _storeLocation = storeLocation;
    }

    /// <inheritdoc/>
    public CertificateSourceKind Kind
        => CertificateSourceKind.Store;

    /// <inheritdoc/>
    public string? Location
        => null;

    /// <inheritdoc/>
    public virtual IReadOnlyList<CertificateInfo> List()
    {
        using X509Store store = new(_storeName, _storeLocation);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        List<CertificateInfo> result = [];
        foreach (X509Certificate2 cert in store.Certificates)
        {
            // Id and Thumbprint are the same string here: this store selects by thumbprint, so its selection
            // key *is* the certificate's identity. That coincidence is what let one field do both jobs.
            result.Add(new CertificateInfo(
                cert.Thumbprint, cert.Thumbprint, cert.Subject, cert.Issuer, cert.NotAfter, cert.HasPrivateKey));
        }
        return result;
    }

    /// <inheritdoc/>
    public virtual X509Certificate2? Find(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return null;
        }

        string normalized = reference.Replace(" ", "").Replace("‎", "").Trim().ToUpperInvariant();
        using X509Store store = new(_storeName, _storeLocation);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        foreach (X509Certificate2 cert in store.Certificates)
        {
            if (string.Equals(cert.Thumbprint, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return cert;
            }
        }
        return null;
    }

    #endregion
}
