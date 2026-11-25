using System.Xml.Linq;
using SynapticLens.TestSupport;

namespace SynapticLens.Architecture.Tests;

/// <summary>
/// Every project under <c>src/</c> declares the same runtime identifiers, and they are the ones the app packages
/// for.
/// </summary>
/// <remarks>
/// A project missing a RID fails only in a locked-mode restore <em>for that RID</em>, and only a publish for that
/// platform performs one — so a project left off <c>osx-arm64</c> passes every gate on Windows and Linux and fails
/// the first time anyone packages on a Mac. This makes that drift fail here instead. The expected list is a
/// literal rather than read from any project, so a RID dropped from all eight at once fails too.
/// </remarks>
public class SourceProjectsShareOneRuntimeIdentifierListTests
{
    #region Non-Public Data Members

    private const string Expected = "win-x64;linux-x64;osx-arm64";

    #endregion

    #region Non-Public Properties/Methods

    private static string[] SourceProjects()
        => [.. Directory.EnumerateFiles(
                Path.Combine(RepositoryRoot.Find(), "src"),
                "*.csproj",
                SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)];

    private static string? DeclaredRuntimeIdentifiers(string project)
        => XDocument.Load(project)
            .Descendants("RuntimeIdentifiers")
            .Select(e => e.Value.Trim())
            .SingleOrDefault();

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    // Guards the test below against passing vacuously on an empty enumeration.
    [Fact]
    public void EverySourceProjectIsFound()
        => Assert.Equal(8, SourceProjects().Length);

    [Fact]
    public void EverySourceProjectDeclaresTheSameRuntimeIdentifiers()
    {
        string[] offenders =
        [
            .. SourceProjects()
                .Select(p => (Name: Path.GetFileName(p), Rids: DeclaredRuntimeIdentifiers(p)))
                .Where(p => p.Rids != Expected)
                .Select(p => $"{p.Name}: {p.Rids ?? "(none)"}"),
        ];

        Assert.Empty(offenders);
    }

    #endregion
}
