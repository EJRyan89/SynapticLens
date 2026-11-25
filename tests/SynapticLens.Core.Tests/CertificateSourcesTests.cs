using System.IO.Abstractions.TestingHelpers;
using SynapticLens.Core.Net;

namespace SynapticLens.Core.Tests;

/// <summary>
/// The per-OS choice of certificate source, and the directory the file-based one reads.
/// </summary>
/// <remarks>
/// The platform is an argument rather than read from <c>OperatingSystem</c>, so both branches are reachable
/// from one machine — the branch worth testing is always the one for the platform the test is not running on.
/// </remarks>
public class CertificateSourcesTests
{
    #region Non-Public Data Members

    private const string Directory = "/etc/synapticlens/certificates";

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void WindowsReadsTheOsStore()
    {
        ICertificateSource source = CertificateSources.For(new MockFileSystem(), Directory, isWindows: true);

        Assert.IsType<WindowsCertificateStore>(source);
    }

    // .NET will happily open CurrentUser\My on Linux and macOS — it is a file-backed convention nothing else
    // populates — so the store opening is not evidence it is the right source. The choice is by platform for
    // exactly that reason, and this is the case that would regress if someone made it conditional on the store
    // being readable instead.
    [Fact]
    public void ElsewhereReadsADirectoryOfFiles()
    {
        ICertificateSource source = CertificateSources.For(new MockFileSystem(), Directory, isWindows: false);

        Assert.IsType<FileCertificateSource>(source);
    }

    [Fact]
    public void AConfiguredDirectoryIsUsedAsGiven()
        => Assert.Equal(Directory, CertificateSources.ResolveDirectory(Directory));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NoConfiguredDirectoryFallsBackToAPerUserDefault(string? configured)
    {
        string resolved = CertificateSources.ResolveDirectory(configured);

        Assert.NotEmpty(resolved);
        Assert.EndsWith("certificates", resolved, StringComparison.Ordinal);
        Assert.Contains("SynapticLens", resolved, StringComparison.Ordinal);
    }

    #endregion
}
