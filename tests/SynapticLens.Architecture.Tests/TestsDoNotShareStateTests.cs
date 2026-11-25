using System.Text.RegularExpressions;
using SynapticLens.Architecture.Tests.Common;

namespace SynapticLens.Architecture.Tests;

/// <summary>
/// No test carries state to another test — not through a shared fixture, and not through a mutable static.
/// </summary>
/// <remarks>
/// xUnit already builds a <em>new instance of the test class per test</em>, so an ordinary
/// <c>private readonly</c> field is per-test state and is not what this rule is about. Only two things actually
/// outlive a test: a class/collection fixture, and a mutable static.
/// <para>
/// Both were worth closing rather than watching. Three Api classes shared one
/// <c>WebApplicationFactory&lt;Program&gt;</c>, so every test in each shared one <c>ImportRegistry</c>,
/// <c>StreamManager</c>, <c>WorkspaceManager</c> and <c>MessageLibrary</c> — and the tests that import or
/// promote read their assertions back out of that registry. Nothing depended on it at the time (each passed run
/// on its own), which is precisely why it was worth removing while that was still true.
/// </para>
/// </remarks>
public partial class TestsDoNotShareStateTests
{
    #region Non-Public Data Members

    // A fixture is shared across a class or collection by definition — that is what it is for, and what makes it
    // the thing to look for here. Nothing is exempt today; add an entry with its reason if a genuinely expensive
    // setup ever earns one.
    private static readonly string[] Exempt =
    [
        // This file names the patterns it searches for, so it matches itself.
        "TestsDoNotShareStateTests.cs",
    ];

    #endregion

    #region Non-Public Properties/Methods

    [GeneratedRegex(@"IClassFixture<|ICollectionFixture<|\[Collection\(|CollectionDefinition")]
    private static partial Regex SharesAFixture();

    // Mutable static *fields* only, and the distinction is load-bearing in three ways. `static readonly` and
    // `const` are how these suites hold expected values and compiled regexes; a static *method* holds nothing at
    // all; and an expression-bodied member (`=>`) is computed per call. So the field name must be followed
    // directly by `=` or `;` — a method has `(` there, and `=(?!>)` keeps `=>` out. An earlier version anchored
    // on `static` alone and reported every static helper in the repo.
    [GeneratedRegex(
        @"^\s+(?:private|internal|public|protected)?\s*static\s+(?!readonly\b|partial\b)[\w<>,\[\]. ?]+\s+\w+\s*(?:=(?!>)|;)",
        RegexOptions.Multiline)]
    private static partial Regex HoldsMutableStatic();

    private static IEnumerable<string> Offenders(Func<string, bool> isOffending)
        => SourceTree.TestFiles()
            .Where(f => !Exempt.Contains(Path.GetFileName(f), StringComparer.Ordinal))
            .Where(f => isOffending(File.ReadAllText(f)))
            .Select(f => Path.GetFileName(f))
            .Order(StringComparer.Ordinal);

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void NoTestClassSharesAFixture()
        => Assert.Empty(Offenders(source => SharesAFixture().IsMatch(source)).ToArray());

    [Fact]
    public void NoTestClassHoldsAMutableStatic()
        => Assert.Empty(Offenders(source => HoldsMutableStatic().IsMatch(source)).ToArray());

    #endregion
}
