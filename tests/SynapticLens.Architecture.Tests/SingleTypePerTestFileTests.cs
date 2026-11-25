using SynapticLens.Architecture.Tests.Common;

namespace SynapticLens.Architecture.Tests;

/// <summary>
/// A test file declares exactly one type, so every type is findable by the name of the file it lives in.
/// </summary>
/// <remarks>
/// A type that hides in a file named after something else cannot be found by searching for it, so the next
/// person writes their own. That is not hypothetical here: a free-port helper ended up duplicated across five
/// test files under three different names, and two unrelated fake channels were both called <c>FakeChannel</c>
/// in files named after the tests that happened to need them first.
/// </remarks>
public class SingleTypePerTestFileTests
{
    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void EachTestFileDeclaresAtMostOneType()
    {
        string[] offenders =
        [
            .. SourceTree.TestFiles()
                .Select(f => (File: Path.GetFileName(f), Types: DeclaredTypes.In(f)))
                .Where(f => f.Types.Count > 1)
                .Select(f => $"{f.File} declares {string.Join(", ", f.Types)}")
                .Order(StringComparer.Ordinal),
        ];

        Assert.Empty(offenders);
    }

    #endregion
}
