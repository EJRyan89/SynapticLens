using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using SynapticLens.TestSupport;

namespace SynapticLens.Architecture.Tests.Common;

/// <summary>
/// The repository's C# source as syntax trees, for the layout rules a line filter cannot state.
/// </summary>
/// <remarks>
/// Syntax only, never a compilation: these rules are about how the code is written, so they need no symbols and
/// no references, and parsing stays a fraction of a second. A line filter is the lighter tool and the right one
/// where a rule is local to a line (see <see cref="SourceTree"/>); a tree is needed where the same characters mean
/// different things in different places — the <c>=&gt;</c> of a member and of a lambda, or the expected and
/// actual arguments of an assertion.
/// </remarks>
internal static class SourceSyntax
{
    #region Non-Public Data Members

    private static readonly CSharpParseOptions Options = new(LanguageVersion.Preview);

    private static readonly Lazy<SyntaxTree[]> Production = new(() => Parse(SourceTree.ProductionFiles()));

    private static readonly Lazy<SyntaxTree[]> Tests = new(() => Parse(SourceTree.TestFiles()));

    #endregion

    #region Non-Public Properties/Methods

    private static SyntaxTree[] Parse(IEnumerable<string> paths)
        => [.. paths.Select(path => CSharpSyntaxTree.ParseText(File.ReadAllText(path), Options, path))];

    #endregion

    #region Public Interface

    /// <summary>
    /// Every hand-written C# file under <c>src/</c>, parsed.
    /// </summary>
    /// <returns>One tree per file, its <see cref="SyntaxTree.FilePath"/> the absolute path.</returns>
    public static IReadOnlyList<SyntaxTree> ProductionTrees()
        => Production.Value;

    /// <summary>
    /// Every hand-written C# file under <c>tests/</c>, parsed.
    /// </summary>
    /// <returns>One tree per file, its <see cref="SyntaxTree.FilePath"/> the absolute path.</returns>
    public static IReadOnlyList<SyntaxTree> TestTrees()
        => Tests.Value;

    /// <summary>
    /// A failure line naming the line <paramref name="token"/> sits on, as <c>path:line: text</c> with the path
    /// relative to the repository root.
    /// </summary>
    /// <param name="token">The token the rule objects to.</param>
    /// <returns>The file, the one-based line, and that whole line's text.</returns>
    public static string Describe(SyntaxToken token)
    {
        SyntaxTree tree = token.SyntaxTree!;
        int line = LineOf(token);
        string path = Path.GetRelativePath(RepositoryRoot.Find(), tree.FilePath).Replace('\\', '/');
        return $"{path}:{line + 1}: {tree.GetText().Lines[line].ToString().Trim()}";
    }

    /// <summary>
    /// Fails with every offender on a line of its own.
    /// </summary>
    /// <remarks>
    /// Not <c>Assert.Empty</c>: xUnit shortens each item of a collection it prints, so a list of paths reads as
    /// the same prefix repeated and names nothing.
    /// </remarks>
    /// <param name="offenders">What the rule found.</param>
    /// <param name="rule">The rule, stated once above the list.</param>
    public static void AssertNone(IEnumerable<string> offenders, string rule)
    {
        string[] sorted = [.. offenders.Order(StringComparer.Ordinal)];
        Assert.True(
            sorted.Length == 0,
            $"{rule} — {sorted.Length} offender(s):{Environment.NewLine}{string.Join(Environment.NewLine, sorted)}");
    }

    /// <summary>
    /// The zero-based line <paramref name="token"/> starts on.
    /// </summary>
    /// <param name="token">Any token of a parsed tree.</param>
    /// <returns>Its start line.</returns>
    public static int LineOf(SyntaxToken token)
        => token.GetLocation().GetLineSpan().StartLinePosition.Line;

    #endregion
}
