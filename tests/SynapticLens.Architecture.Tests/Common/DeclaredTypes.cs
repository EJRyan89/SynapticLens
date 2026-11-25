using System.Text.RegularExpressions;

namespace SynapticLens.Architecture.Tests.Common;

/// <summary>
/// Reads the top-level type declarations out of a C# file.
/// </summary>
/// <remarks>
/// Anchored at the start of a line, which is what makes it read only <em>top-level</em> types: every file here
/// uses a file-scoped namespace, so a top-level type sits at column 0 and a nested one is indented. Without that
/// anchor the twelve private records nested inside <c>IheMessageProfiles</c> would each count as a type in their
/// own right and the rule would be unsatisfiable.
/// </remarks>
internal static partial class DeclaredTypes
{
    #region Non-Public Properties/Methods

    // The modifier list matters as much as the keyword list: a `partial` type that the pattern failed to match
    // would be silently exempt from every rule built on this.
    [GeneratedRegex(
        @"^(?:public|internal)\s+(?:sealed\s+|abstract\s+|static\s+|partial\s+|readonly\s+|ref\s+)*(?:class|record|enum|interface|struct)\s+(\w+)",
        RegexOptions.Multiline)]
    private static partial Regex TopLevelDeclaration();

    #endregion

    #region Public Interface

    /// <summary>
    /// The names of the types a file declares at top level, in declaration order.
    /// </summary>
    /// <param name="path">The C# file to read.</param>
    /// <returns>Type names; empty for a file that declares none, such as one holding only usings.</returns>
    public static IReadOnlyList<string> In(string path)
        => [.. TopLevelDeclaration().Matches(File.ReadAllText(path)).Select(m => m.Groups[1].Value)];

    #endregion
}
