using System.Security.Cryptography.X509Certificates;

namespace SynapticLens.Core.Net;

/// <summary>
/// Summary of a certificate this platform can offer, for UI selection.
/// </summary>
/// <remarks>
/// <paramref name="Id"/> and <paramref name="Thumbprint"/> are two different things and both are needed.
/// <paramref name="Id"/> is the key <em>this source</em> selects on — a thumbprint for the OS store, a file
/// name for a directory of PEM files — and is what goes back in as <c>Find</c>'s argument.
/// <paramref name="Thumbprint"/> is the certificate's own identity, which is what a client pins against
/// whatever the source. They are equal under a store, which is why one field did both jobs until a second
/// source existed.
/// </remarks>
public sealed record CertificateInfo(
    string Id,
    string Thumbprint,
    string Subject,
    string Issuer,
    DateTime NotAfter,
    bool HasPrivateKey);

/// <summary>
/// What kind of thing a certificate source reads.
/// </summary>
/// <remarks>
/// A discriminator rather than a sentence: a client renders its own wording from this, because prose composed
/// here could only ever be English. It also gives a picker something to say when it is empty — "no certificates
/// installed" and "this platform reads a directory, and it is empty" are different messages.
/// </remarks>
public enum CertificateSourceKind
{
    /// <summary>
    /// The operating system's certificate store.
    /// </summary>
    Store,

    /// <summary>
    /// A directory of PEM files.
    /// </summary>
    Files
}

/// <summary>
/// Where certificates come from on this platform.
/// </summary>
/// <remarks>
/// One implementation per operating system, chosen by <see cref="CertificateSources"/>. The point of the split
/// is that they are not held in lockstep: Windows reads the OS store, which is the promise
/// <c>design.md</c> records, while a platform without a meaningful user store reads files — and each is free to
/// improve without disturbing the others.
/// </remarks>
public interface ICertificateSource
{
    #region Public Interface

    /// <summary>
    /// What this source reads, so a client can describe it without knowing which implementation it is.
    /// </summary>
    CertificateSourceKind Kind { get; }

    /// <summary>
    /// Where this source reads from when that is a path a person can act on, otherwise null.
    /// </summary>
    /// <remarks>
    /// Null for the OS store, which has no path worth showing. A directory here is what turns an empty picker
    /// from a dead end into an instruction.
    /// </remarks>
    string? Location { get; }

    /// <summary>
    /// Enumerates the certificates available for selection.
    /// </summary>
    /// <returns>Every certificate this source can offer, which may be empty.</returns>
    IReadOnlyList<CertificateInfo> List();

    /// <summary>
    /// Loads one certificate by whatever reference this source selects on.
    /// </summary>
    /// <param name="reference">The source-specific identifier; a thumbprint or a file name.</param>
    /// <returns>The certificate, or null when the reference names nothing this source holds.</returns>
    X509Certificate2? Find(string? reference);

    #endregion
}
