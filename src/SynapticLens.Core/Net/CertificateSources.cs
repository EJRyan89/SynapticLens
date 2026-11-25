using System.IO.Abstractions;

namespace SynapticLens.Core.Net;

/// <summary>
/// Chooses the certificate source for a platform.
/// </summary>
/// <remarks>
/// The one place the per-OS decision is made, so the implementations never have to know about each other. They
/// are deliberately not held in lockstep: Windows reads the OS store and keeps the behaviour
/// <c>design.md</c> records, while everything else reads a directory of PEM files and is free to improve on its
/// own schedule — macOS starting here and able to gain a Keychain source later without disturbing either.
/// </remarks>
public static class CertificateSources
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Environment variable naming the directory of PEM files, read by every process that needs a source.
    /// </summary>
    /// <remarks>
    /// An environment variable rather than a setting, because the API and the out-of-process worker both need
    /// the answer and the worker is spawned by the API — so it inherits one without a second channel having to
    /// carry it. The Electron main process sets it and creates the directory, the same way it does for the
    /// message library.
    /// <para>
    /// Not a user-facing setting, deliberately. What makes an empty picker usable is the UI naming the
    /// directory, which <c>GET /api/certificates</c> reports; letting an operator move it would additionally
    /// need an API restart to take effect, since the source is constructed once at startup.
    /// </para>
    /// </remarks>
    public const string DirectoryVariable = "SYNAPTICLENS_CERTIFICATES_PATH";

    /// <summary>
    /// Resolves the certificate directory, falling back to a per-user default.
    /// </summary>
    /// <param name="configured">Directory supplied by the host, usually from the environment; may be null.</param>
    /// <returns>The directory a file-based source should read.</returns>
    public static string ResolveDirectory(string? configured)
        => string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SynapticLens",
                "certificates")
            : configured;

    /// <summary>
    /// Creates the source this platform should use.
    /// </summary>
    /// <param name="fileSystem">File system the file-based source reads through.</param>
    /// <param name="directory">Directory of PEM files, used only where the store is not.</param>
    /// <param name="isWindows">Whether the host is Windows, which decides the source.</param>
    /// <returns>The certificate source for the platform.</returns>
    /// <remarks>
    /// The platform arrives as an argument rather than being read from <c>OperatingSystem</c>, for the reason
    /// <c>WorkerLauncherResolver</c> gives: the branch worth testing is always the one for the platform the
    /// test is not running on.
    /// </remarks>
    public static ICertificateSource For(IFileSystem fileSystem, string directory, bool isWindows)
        => isWindows ? new WindowsCertificateStore() : new FileCertificateSource(fileSystem, directory);

    #endregion
}
