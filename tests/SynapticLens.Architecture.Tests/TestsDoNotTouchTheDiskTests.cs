using System.Text.RegularExpressions;
using SynapticLens.Architecture.Tests.Common;

namespace SynapticLens.Architecture.Tests;

/// <summary>
/// A test reaches the file system only where reading the repository is the point of the test.
/// </summary>
/// <remarks>
/// Real disk I/O makes a test slower, dependent on a writable temp folder, and prone to leaving files behind
/// when a run is killed — which happened repeatedly while chasing the parallel-load flake. Production code takes
/// a seam instead: <c>MessageLibrary</c> an <c>IFileSystem</c>, <c>FileSink</c> a <c>Stream</c>.
/// <para>
/// The exceptions are the checks that read the repository's own source, including this one. Abstracting those
/// would defeat them: a rule about what files exist and what they are named cannot be verified against an
/// imaginary file system.
/// </para>
/// <para>
/// **Scope: unit-test projects under <c>tests/</c>.** <c>SourceTree.TestFiles()</c> enumerates that tree, and the
/// exception list below is keyed by file name — which works only while every entry is a considered, countable
/// exception. The Playwright smoke suite (<c>app/smoke/</c>) is deliberately outside it: driving the packaged app
/// over real sockets, real disk and real processes is its entire premise, so it is out of scope by construction
/// rather than by exemption. **If a C# smoke helper is ever added under <c>tests/</c>, exclude it at the project
/// level** — listing its files here one by one would empty this list of meaning.
/// </para>
/// </remarks>
public partial class TestsDoNotTouchTheDiskTests
{
    #region Non-Public Data Members

    // Each reads the repository's own source, which is the thing it is asserting about.
    //   SourceTree.cs                     — enumerates src/ and tests/ for the organisation rules.
    //   SourceSyntax.cs                   — parses those same files into syntax trees for the layout rules.
    //   TestsDoNotTouchTheDiskTests.cs    — this file.
    //   DeclaredTypes.cs                  — reads a file to list the types it declares.
    //   TestClassSurfaceTests.cs          — reads test sources to inspect what each test class exposes.
    //   OneInMemoryChannelTests.cs        — greps test sources for declarations of the transport channel.
    //   OneRepositoryRootFinderTests.cs   — greps test sources for the solution-marker filename.
    //   TestSupportHoldsNoTestsTests.cs   — greps the support project's sources for test attributes.
    //   TestsDoNotShareStateTests.cs      — greps test sources for shared fixtures and mutable statics.
    //   MembersSitInTheRightRegionTests.cs — reads sources to pair each member with its enclosing region.
    //   SummaryTagsSitOnTheirOwnLinesTests.cs — reads sources for doc-comment layout, which is invisible to a
    //                                       compiled assembly.
    //   RepositoryRoot.cs                 — the shared walk-up itself; locating a file is its whole job.
    //   RepoLayout.cs                     — the conformance suite's equivalent of SourceTree.
    //   SuiteRulesTests.cs                — asserts the conformance suite's own rules over its source.
    //   TraceabilityTests.cs              — regenerates the traceability matrix from the catalogue.
    //   ListeningPortTests.cs             — greps test sources for the pre-allocated-port pattern.
    //   TestsDoNotOpenSocketsTests.cs     — greps test sources for concrete transports; the network's
    //                                       equivalent of this rule, and it reads the repository the same way.
    //   ProfileCatalogueHasFrontendProseTests.cs — reads the renderer's en catalog to check every served profile
    //                                       has a name; the file it asserts about is the one it opens.
    //   SupportedStandardsDocTests.cs     — regenerates the supported-standards list from the catalogues, the job
    //                                       TraceabilityTests does for the traceability matrix.
    //   GazelleProfilesStateTheirLicenceTests.cs — reads the stored IHE profiles and their provenance files; the
    //                                       licence each states is the thing it asserts about.
    //   SourceProjectsShareOneRuntimeIdentifierListTests.cs — reads each src/ project file for the RIDs it
    //                                       declares; the project files are what it asserts about.
    //   CodeQLModelsNameRealMembersTests.cs — reads the CodeQL model pack for the members its rows name; the rows
    //                                       are what it asserts about.
    //   CodeQLBarriersNameRealTypesTests.cs — reads the custom CodeQL query for the types its barriers name; the
    //                                       query is what it asserts about.
    private static readonly string[] ReadTheRepositoryOnPurpose =
    [
        "SourceTree.cs",
        "SourceSyntax.cs",
        "TestsDoNotTouchTheDiskTests.cs",
        "DeclaredTypes.cs",
        "TestClassSurfaceTests.cs",
        "OneInMemoryChannelTests.cs",
        "OneRepositoryRootFinderTests.cs",
        "TestSupportHoldsNoTestsTests.cs",
        "TestsDoNotShareStateTests.cs",
        "MembersSitInTheRightRegionTests.cs",
        "SummaryTagsSitOnTheirOwnLinesTests.cs",
        "RepositoryRoot.cs",
        "RepoLayout.cs",
        "SuiteRulesTests.cs",
        "TraceabilityTests.cs",
        "ListeningPortTests.cs",
        "TestsDoNotOpenSocketsTests.cs",
        "ProfileCatalogueHasFrontendProseTests.cs",
        "SupportedStandardsDocTests.cs",
        "GazelleProfilesStateTheirLicenceTests.cs",
        "SourceProjectsShareOneRuntimeIdentifierListTests.cs",
        "CodeQLModelsNameRealMembersTests.cs",
        "CodeQLBarriersNameRealTypesTests.cs",
    ];

    #endregion

    #region Non-Public Properties/Methods

    // The static BCL types, not the same names reached through a seam. The lookbehind is what draws that line,
    // and it has to cover every alternative: `_fileSystem.Path.GetTempPath()` on a MockFileSystem is a mock call,
    // and an earlier version of this pattern that anchored only the first alternative reported it as disk access.
    [GeneratedRegex(@"(?<![.\w])(?:File\.[A-Z]|Directory\.[A-Z]|Path\.GetTempPath)")]
    private static partial Regex ConcreteFileSystemUse();

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void OnlyTheRepositoryReadingChecksUseTheFileSystemDirectly()
    {
        string[] offenders =
        [
            .. SourceTree.TestFiles()
                .Where(f => !ReadTheRepositoryOnPurpose.Contains(Path.GetFileName(f), StringComparer.Ordinal))
                .Where(f => ConcreteFileSystemUse().IsMatch(File.ReadAllText(f)))
                .Select(f => Path.GetFileName(f))
                .Order(StringComparer.Ordinal),
        ];

        Assert.Empty(offenders);
    }

    #endregion
}
