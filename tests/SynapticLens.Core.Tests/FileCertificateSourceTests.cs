using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Security.Cryptography.X509Certificates;
using NSubstitute;
using SynapticLens.Core.Net;
using SynapticLens.Core.Tests.Common;

namespace SynapticLens.Core.Tests;

/// <summary>
/// The certificate source for platforms with no user store worth reading: a directory of PEM files.
/// </summary>
/// <remarks>
/// Everything here runs against an in-memory file system and certificates minted in the test, so no OS store is
/// opened and no fixture file is checked in.
/// </remarks>
public class FileCertificateSourceTests
{
    #region Non-Public Data Members

    private const string Directory = "/etc/synapticlens/certificates";

    #endregion

    #region Non-Public Properties/Methods

    private static MockFileSystem DirectoryWith(params (string Name, string Content)[] files)
    {
        MockFileSystem fileSystem = new();
        fileSystem.AddDirectory(Directory);
        foreach ((string name, string content) in files)
        {
            fileSystem.AddFile(fileSystem.Path.Combine(Directory, name), new MockFileData(content));
        }

        return fileSystem;
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void ListsEveryPemInTheDirectory()
    {
        MockFileSystem fileSystem = DirectoryWith(
            ("server.pem", NetFixtures.SelfSignedPem("server")),
            ("client.pem", NetFixtures.SelfSignedPem("client")));

        FileCertificateSource source = new(fileSystem, Directory);

        Assert.Equal(2, source.List().Count);
        Assert.Contains(source.List(), c => c.Subject.Contains("server", StringComparison.Ordinal));
        Assert.Contains(source.List(), c => c.Subject.Contains("client", StringComparison.Ordinal));
    }

    // Selection is by file name, but the identity reported is the certificate's own thumbprint — a client pins
    // against that, and it is not the same thing as the name that picked the file.
    [Fact]
    public void ReportsTheRealThumbprintAlthoughItSelectsByFileName()
    {
        string pem = NetFixtures.SelfSignedPem();
        using X509Certificate2 expected = X509Certificate2.CreateFromPem(pem);
        MockFileSystem fileSystem = DirectoryWith(("server.pem", pem));

        FileCertificateSource source = new(fileSystem, Directory);

        Assert.Equal(expected.Thumbprint, Assert.Single(source.List()).Thumbprint);
    }

    // The invariant, and the one whose absence let a real defect ship: whatever `List` hands out as an `Id`
    // must be something `Find` accepts, and must come back as the same certificate. Nothing else here asserted
    // the round trip — `Find` was exercised with a literal file name while `List` reported thumbprints, so both
    // halves passed and the pair was broken. Asserted over every entry rather than a sample, because a sample
    // is exactly what would have kept passing.
    //
    // There is deliberately no unit equivalent for WindowsCertificateStore: its round trip needs a real
    // CurrentUser\My, which a unit test must not read. The smoke TLS flow covers it, and covers it properly —
    // it picks from the rendered dropdown and the app resolves that selection, which is List and Find end to
    // end through the UI.
    [Fact]
    public void EveryListedIdFindsTheSameCertificateAgain()
    {
        MockFileSystem fileSystem = DirectoryWith(
            ("server.pem", NetFixtures.SelfSignedPem("server")),
            ("client.pem", NetFixtures.SelfSignedPem("client")),
            ("public-only.pem", NetFixtures.SelfSignedPem("public", withPrivateKey: false)));

        FileCertificateSource source = new(fileSystem, Directory);

        IReadOnlyList<CertificateInfo> listed = source.List();
        Assert.Equal(3, listed.Count);
        foreach (CertificateInfo entry in listed)
        {
            using X509Certificate2? found = source.Find(entry.Id);
            Assert.NotNull(found);
            Assert.Equal(entry.Thumbprint, found.Thumbprint);
        }
    }

    [Fact]
    public void FindsACertificateByFileName()
    {
        MockFileSystem fileSystem = DirectoryWith(
            ("server.pem", NetFixtures.SelfSignedPem("server")),
            ("client.pem", NetFixtures.SelfSignedPem("client")));

        FileCertificateSource source = new(fileSystem, Directory);

        using X509Certificate2? found = source.Find("client.pem");
        Assert.NotNull(found);
        Assert.Contains("client", found.Subject, StringComparison.Ordinal);
    }

    [Fact]
    public void ACertificateCarryingItsKeyCanServeAndSaysSo()
    {
        MockFileSystem fileSystem = DirectoryWith(("server.pem", NetFixtures.SelfSignedPem()));

        FileCertificateSource source = new(fileSystem, Directory);

        Assert.True(Assert.Single(source.List()).HasPrivateKey);
        using X509Certificate2? found = source.Find("server.pem");
        Assert.True(found!.HasPrivateKey);
    }

    // Loadable, listable, and unable to serve. Reporting it accurately is the point: the alternative is a
    // handshake that fails later for a reason the picker already knew.
    [Fact]
    public void ACertificateWithNoKeyIsStillOfferedButNotAsOneThatCanServe()
    {
        MockFileSystem fileSystem = DirectoryWith(
            ("public-only.pem", NetFixtures.SelfSignedPem(withPrivateKey: false)));

        FileCertificateSource source = new(fileSystem, Directory);

        Assert.False(Assert.Single(source.List()).HasPrivateKey);
    }

    [Fact]
    public void AMalformedFileIsSkippedRatherThanHidingTheGoodOnes()
    {
        MockFileSystem fileSystem = DirectoryWith(
            ("broken.pem", "not a certificate"),
            ("server.pem", NetFixtures.SelfSignedPem()));

        FileCertificateSource source = new(fileSystem, Directory);

        Assert.Single(source.List());
        Assert.Null(source.Find("broken.pem"));
    }

    [Fact]
    public void ANameThatIsNotThereFindsNothing()
    {
        MockFileSystem fileSystem = DirectoryWith(("server.pem", NetFixtures.SelfSignedPem()));

        FileCertificateSource source = new(fileSystem, Directory);

        Assert.Null(source.Find("absent.pem"));
        Assert.Null(source.Find(null));
        Assert.Null(source.Find("   "));
    }

    // A directory nobody has created yet holds no certificates, which is exactly what it should report. This
    // asserted a throw until CI proved the cost: the Api resolves this source on every non-Windows machine, so
    // `GET /api/certificates` answered 500 on any host without the directory — which is every fresh install.
    // The distinction worth keeping is unreadability, not absence, and that is the case below.
    [Fact]
    public void ADirectoryThatIsNotThereYetHoldsNoCertificates()
    {
        MockFileSystem fileSystem = new();

        FileCertificateSource source = new(fileSystem, Directory);

        Assert.Empty(source.List());
        Assert.Null(source.Find("server.pem"));
    }

    // The other half, and the one that must not be swallowed: a directory that exists and cannot be *read* is
    // "I could not look", a different answer from "nothing is here". Substituted rather than mocked through
    // MockFileSystem, which has no notion of permissions — the point is that the per-file catch inside Load
    // does not extend over enumeration, so a directory-level failure still reaches the caller.
    [Fact]
    public void ADirectoryThatCannotBeReadDoesNotReportAsEmpty()
    {
        IFileSystem fileSystem = Substitute.For<IFileSystem>();
        fileSystem.Directory.Exists(Directory).Returns(true);
        fileSystem.Directory.EnumerateFiles(Directory, Arg.Any<string>())
            .Returns(_ => throw new UnauthorizedAccessException("Access to the path is denied."));

        FileCertificateSource source = new(fileSystem, Directory);

        Assert.Throws<UnauthorizedAccessException>(source.List);
    }

    // A reference is a file name, not a path. Without reducing it, "../../secrets/key.pem" would read outside
    // the directory the operator configured.
    [Theory]
    [InlineData("../server.pem")]
    [InlineData("/etc/passwd/../synapticlens/certificates/server.pem")]
    public void AReferenceCannotReachOutsideTheConfiguredDirectory(string reference)
    {
        MockFileSystem fileSystem = DirectoryWith(("server.pem", NetFixtures.SelfSignedPem()));

        FileCertificateSource source = new(fileSystem, Directory);

        // Reduced to its file name, so it resolves to the one inside the directory rather than to anything the
        // traversal named.
        using X509Certificate2? found = source.Find(reference);
        Assert.NotNull(found);
    }

    #endregion
}
