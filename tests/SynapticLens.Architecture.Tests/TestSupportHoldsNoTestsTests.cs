using SynapticLens.Architecture.Tests.Common;
using SynapticLens.TestSupport;

namespace SynapticLens.Architecture.Tests;

/// <summary>
/// <c>SynapticLens.TestSupport</c> is where shared helpers for the test projects live — never tests, and never
/// a test framework to write them with.
/// </summary>
/// <remarks>
/// Both halves are gated because both fail quietly. A <c>[Fact]</c> there would read correctly in review and
/// then never run, because the project deliberately has no <c>Microsoft.NET.Test.Sdk</c> and no runner — and a
/// test that silently does not execute reports success it never earned. Re-adding a test framework to let one
/// be written is the same defect one step earlier, and it breaks something else on the way: an IDE test
/// explorer decides a project is a test project from its framework reference rather than from
/// <c>IsTestProject</c>, hosts this library, and fails on a deps.json naming package assemblies a library
/// never copies to its output.
/// </remarks>
public class TestSupportHoldsNoTestsTests
{
    #region Non-Public Data Members

    private const string SupportProject = "SynapticLens.TestSupport";

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void TheSupportProjectDeclaresNoTests()
    {
        string segment = $"{Path.DirectorySeparatorChar}{SupportProject}{Path.DirectorySeparatorChar}";
        string[] offenders =
        [
            .. SourceTree.TestFiles()
                .Where(f => f.Contains(segment, StringComparison.Ordinal))
                .Where(f =>
                {
                    string source = File.ReadAllText(f);
                    return source.Contains("[Fact]", StringComparison.Ordinal)
                        || source.Contains("[Theory]", StringComparison.Ordinal);
                })
                .Select(f => Path.GetFileName(f))
                .Order(StringComparer.Ordinal),
        ];

        Assert.Empty(offenders);
    }

    [Fact]
    public void TheSupportProjectReferencesNoTestFramework()
    {
        string[] testFrameworks = ["xunit", "Microsoft.NET.Test.Sdk", "NUnit", "MSTest"];
        string project = Path.Combine(
            RepositoryRoot.Find(),
            "tests",
            SupportProject,
            $"{SupportProject}.csproj");

        string[] offenders =
        [
            .. File.ReadLines(project)
                .Where(l => l.Contains("PackageReference", StringComparison.Ordinal))
                .Where(l => testFrameworks.Any(f => l.Contains(f, StringComparison.OrdinalIgnoreCase)))
                .Select(l => l.Trim())
                .Order(StringComparer.Ordinal),
        ];

        Assert.Empty(offenders);
    }

    #endregion
}
