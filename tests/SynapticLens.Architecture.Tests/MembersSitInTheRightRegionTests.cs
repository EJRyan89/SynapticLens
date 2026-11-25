using SynapticLens.Architecture.Tests.Common;

namespace SynapticLens.Architecture.Tests;

/// <summary>
/// Every member sits in the region its accessibility calls for, and a test method sits in <c>Test Methods</c>.
/// </summary>
/// <remarks>
/// The regions only help if they are true. A private helper filed under <c>Public Interface</c> makes the region
/// a decoration, and once one member is in the wrong place the next reader has no reason to trust any of them.
/// <para>
/// The region context is tracked with an explicit <b>stack</b>, which is the whole difficulty: a nested type has
/// its own three regions, so anything that simply clears the current region on <c>#endregion</c> loses the outer
/// context and silently stops checking the rest of the file. Two throwaway scripts written while scoping this
/// rule got it wrong in exactly that way — one under-reported, the other reported a clean zero — which is why
/// this lives in C# with a stack rather than in a grep.
/// </para>
/// </remarks>
public class MembersSitInTheRightRegionTests
{
    #region Non-Public Data Members

    private const string TestMethods = "Test Methods";
    private const string PublicInterface = "Public Interface";
    private const string NonPublicPrefix = "Non-Public";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Each member declaration in <paramref name="path"/> paired with the region enclosing it.
    /// </summary>
    private static IEnumerable<(int Line, string Region, string Text, bool IsTest)> Members(string path)
    {
        string[] lines = File.ReadAllLines(path);
        Stack<string> regions = new();
        bool test = false;

        for (int i = 0; i < lines.Length; i++)
        {
            string trimmed = lines[i].TrimStart();

            if (trimmed.StartsWith("#region", StringComparison.Ordinal))
            {
                regions.Push(trimmed["#region".Length..].Trim());
                continue;
            }

            if (trimmed.StartsWith("#endregion", StringComparison.Ordinal))
            {
                if (regions.Count > 0)
                {
                    regions.Pop();
                }

                continue;
            }

            // An attribute marks the *next* member, so the flag is carried forward rather than read in place.
            if (trimmed.StartsWith("[Fact]", StringComparison.Ordinal)
                || trimmed.StartsWith("[Theory]", StringComparison.Ordinal))
            {
                test = true;
                continue;
            }

            int indent = lines[i].Length - trimmed.Length;
            bool declaration = trimmed.StartsWith("public ", StringComparison.Ordinal)
                || trimmed.StartsWith("private ", StringComparison.Ordinal)
                || trimmed.StartsWith("internal ", StringComparison.Ordinal)
                || trimmed.StartsWith("protected ", StringComparison.Ordinal);

            // 4 = a member of a top-level type, 8 = a member of a nested one. Anything deeper is a statement.
            if (!declaration || (indent != 4 && indent != 8) || regions.Count == 0)
            {
                continue;
            }

            yield return (i + 1, regions.Peek(), trimmed, test);
            test = false;
        }
    }

    /// <summary>
    /// Every region header in <paramref name="path"/> that repeats inside one type body.
    /// </summary>
    /// <remarks>
    /// The convention names three regions, or four in a test class, so a second copy is always a mistake — and an
    /// invisible one, because the duplicate is usually empty and reads as the real region until you look for the
    /// members that should be in it. Eight files had drifted this way before anything looked.
    /// <para>
    /// Type bodies are told apart by indentation, the same 4-versus-8 distinction <see cref="Members"/> draws: a
    /// type declaration clears the names seen one level in, so both a file's several top-level types and a nested
    /// type inside one of them start counting afresh.
    /// </para>
    /// </remarks>
    private static IEnumerable<string> RepeatedRegions(string path)
    {
        string[] lines = File.ReadAllLines(path);
        Dictionary<int, HashSet<string>> seen = [];

        for (int i = 0; i < lines.Length; i++)
        {
            string trimmed = lines[i].TrimStart();
            int indent = lines[i].Length - trimmed.Length;

            if (trimmed.StartsWith("#region", StringComparison.Ordinal))
            {
                if (!seen.TryGetValue(indent, out HashSet<string>? names))
                {
                    names = new(StringComparer.Ordinal);
                    seen[indent] = names;
                }

                if (!names.Add(trimmed["#region".Length..].Trim()))
                {
                    yield return $"{Path.GetFileName(path)}:{i + 1} {trimmed}";
                }

                continue;
            }

            if (IsTypeDeclaration(trimmed))
            {
                seen.Remove(indent + 4);
            }
        }
    }

    /// <summary>
    /// Whether a line declares a type, as opposed to a member that merely mentions one.
    /// </summary>
    private static bool IsTypeDeclaration(string trimmed)
        => (trimmed.StartsWith("public ", StringComparison.Ordinal)
                || trimmed.StartsWith("private ", StringComparison.Ordinal)
                || trimmed.StartsWith("internal ", StringComparison.Ordinal)
                || trimmed.StartsWith("protected ", StringComparison.Ordinal)
                || trimmed.StartsWith("sealed ", StringComparison.Ordinal)
                || trimmed.StartsWith("abstract ", StringComparison.Ordinal)
                || trimmed.StartsWith("static ", StringComparison.Ordinal))
            && (trimmed.Contains(" class ", StringComparison.Ordinal)
                || trimmed.Contains(" record ", StringComparison.Ordinal)
                || trimmed.Contains(" interface ", StringComparison.Ordinal)
                || trimmed.Contains(" struct ", StringComparison.Ordinal)
                || trimmed.Contains(" enum ", StringComparison.Ordinal));

    private static IEnumerable<string> Offenders(
        IEnumerable<string> files,
        Func<(int Line, string Region, string Text, bool IsTest), bool> isOffending)
        => files
            .SelectMany(f => Members(f).Where(isOffending).Select(m => $"{Path.GetFileName(f)}:{m.Line} {m.Text}"))
            .Order(StringComparer.Ordinal);

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void ATypeDeclaresEachRegionOnce()
    {
        string[] offenders =
        [
            .. SourceTree.ProductionFiles().Concat(SourceTree.TestFiles())
                .SelectMany(RepeatedRegions)
                .Order(StringComparer.Ordinal),
        ];

        Assert.Empty(offenders);
    }

    [Fact]
    public void ATestMethodSitsInTheTestMethodsRegion()
    {
        string[] offenders =
        [
            .. Offenders(SourceTree.TestFiles(), m => m.IsTest && m.Region != TestMethods),
        ];

        Assert.Empty(offenders);
    }

    [Fact]
    public void NoPublicMemberHidesInANonPublicRegion()
    {
        string[] offenders =
        [
            .. Offenders(
                SourceTree.ProductionFiles().Concat(SourceTree.TestFiles()),
                m => m.Text.StartsWith("public ", StringComparison.Ordinal)
                    && m.Region.StartsWith(NonPublicPrefix, StringComparison.Ordinal)),
        ];

        Assert.Empty(offenders);
    }

    [Fact]
    public void NoNonPublicMemberSitsInThePublicInterface()
    {
        // No exemption for nested types. Filing them all under Public Interface is what lets a private transport
        // channel look correct; a private nested type belongs in
        // Non-Public Properties/Methods or in a file of its own. There are no public nested types in the repo,
        // so the rule needs no carve-out at all.
        string[] offenders =
        [
            .. Offenders(
                SourceTree.ProductionFiles().Concat(SourceTree.TestFiles()),
                m => m.Region == PublicInterface
                    && (m.Text.StartsWith("private ", StringComparison.Ordinal)
                        || m.Text.StartsWith("internal ", StringComparison.Ordinal))),
        ];

        Assert.Empty(offenders);
    }

    #endregion
}
