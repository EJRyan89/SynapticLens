using System.Text.RegularExpressions;
using SynapticLens.Architecture.Tests.Common;

namespace SynapticLens.Architecture.Tests;

/// <summary>
/// A class holding tests exposes nothing public but its tests, its constructor and its disposal.
/// </summary>
/// <remarks>
/// A public helper on a test class is a helper with nowhere to live: it is reachable only by the tests that
/// happen to sit beside it, and invisible to anyone who would reuse it. The fix is always a helper class of its
/// own, which the single-type-per-file rule then makes findable.
/// <para>
/// This starts green — the split that satisfies that rule moved every helper out of a file containing tests, so
/// nothing violates it today. It is here to stop the pattern coming back.
/// </para>
/// </remarks>
public partial class TestClassSurfaceTests
{
    #region Non-Public Data Members

    // xUnit requires a MemberData source to be public, so a member named by one is exempt. Detected from the
    // attribute rather than kept in a list, so a new source needs no maintenance here.
    [GeneratedRegex(@"MemberData\(nameof\((\w+)\)")]
    private static partial Regex MemberDataSource();

    // Class members sit one indent in. Anything deeper belongs to a nested type and is not the class's surface.
    [GeneratedRegex(@"^ {4}public\s+(?!class|record|enum|interface|struct|const)", RegexOptions.Multiline)]
    private static partial Regex PublicMember();

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The public members of a test class that are neither tests, constructors nor disposal.
    /// </summary>
    private static IEnumerable<string> UnexpectedMembers(string path)
    {
        string source = File.ReadAllText(path);
        if (!source.Contains("[Fact]", StringComparison.Ordinal)
            && !source.Contains("[Theory]", StringComparison.Ordinal))
        {
            yield break; // holds no tests, so it is a helper file and its surface is its whole point
        }

        string[] lines = source.Split('\n');
        IReadOnlyList<string> declared = DeclaredTypes.In(path);
        HashSet<string> exempt = new(
            MemberDataSource().Matches(source).Select(m => m.Groups[1].Value),
            StringComparer.Ordinal);

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (!PublicMember().IsMatch(line))
            {
                continue;
            }

            string preceding = string.Join('\n', lines.Skip(Math.Max(0, i - 4)).Take(Math.Min(4, i)));
            bool isTest = preceding.Contains("[Fact]", StringComparison.Ordinal)
                || preceding.Contains("[Theory]", StringComparison.Ordinal)
                || preceding.Contains("[InlineData", StringComparison.Ordinal)
                || preceding.Contains("[MemberData", StringComparison.Ordinal);
            bool isConstructor = declared.Any(t => line.Contains($"public {t}(", StringComparison.Ordinal));
            bool isDisposal = line.Contains("Dispose", StringComparison.Ordinal);
            bool isMemberDataSource = exempt.Any(n => line.Contains($" {n}(", StringComparison.Ordinal));

            if (!isTest && !isConstructor && !isDisposal && !isMemberDataSource)
            {
                yield return $"{Path.GetFileName(path)}:{i + 1} {line.Trim()}";
            }
        }
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void ATestClassExposesOnlyItsTests()
    {
        string[] offenders =
        [
            .. SourceTree.TestFiles().SelectMany(UnexpectedMembers).Order(StringComparer.Ordinal),
        ];

        Assert.Empty(offenders);
    }

    #endregion
}
