using SynapticLens.Architecture.Tests.Common;

namespace SynapticLens.Architecture.Tests;

/// <summary>
/// One way to find the repository root for the unit suites, plus the conformance suite's own.
/// </summary>
/// <remarks>
/// This walk-up existed three times with byte-identical bodies, down to the exception message —
/// <c>SourceTree</c>, <c>RepoLayout</c>, and a private copy inside <c>ListeningPortTests</c>. The shared one is
/// <c>RepositoryRoot</c> in <c>SynapticLens.TestSupport</c>; the conformance suite keeps its own for the reason
/// given in <see cref="OneInMemoryChannelTests"/>.
/// <para>
/// Detected by the marker filename rather than by the walk-up shape: the loop can be rewritten a dozen ways, but
/// any implementation has to name the file it is looking for, which makes the name the honest thing to grep.
/// </para>
/// </remarks>
public class OneRepositoryRootFinderTests
{
    #region Non-Public Data Members

    private const string SolutionMarker = "SynapticLens" + ".slnx"; // split so this file is not its own offender

    // Keyed on the path, for the reason given in OneInMemoryChannelTests: a file-name exemption lets the copy
    // come back anywhere under that name.
    private static readonly string[][] MayNameTheMarker =
    [
        ["SynapticLens.TestSupport", "RepositoryRoot.cs"],               // the shared one
        ["SynapticLens.Conformance.Tests", "Common", "RepoLayout.cs"],  // deliberately not shared
    ];

    #endregion

    #region Non-Public Properties/Methods

    private static bool IsAllowed(string file)
        => MayNameTheMarker.Any(parts => file.EndsWith(Path.Combine(parts), StringComparison.Ordinal));

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void OnlyTheSharedFinderAndTheConformanceSuitesOwnLocateTheRoot()
    {
        string[] offenders =
        [
            .. SourceTree.TestFiles()
                .Where(f => !IsAllowed(f))
                .Where(f => File.ReadAllText(f).Contains(SolutionMarker, StringComparison.Ordinal))
                .Select(f => Path.GetFileName(f))
                .Order(StringComparer.Ordinal),
        ];

        Assert.Empty(offenders);
    }

    #endregion
}
