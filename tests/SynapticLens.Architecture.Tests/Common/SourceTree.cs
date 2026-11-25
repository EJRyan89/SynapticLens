using SynapticLens.TestSupport;

namespace SynapticLens.Architecture.Tests.Common;

/// <summary>
/// Locates the repository's C# source from the test binaries, for the rules that are about <em>files</em>.
/// </summary>
/// <remarks>
/// Read as text rather than through reflection because a compiled assembly records types, not the files they
/// were declared in — so which file a type lives in, and what a file is named, are invisible to a
/// reflection-based check.
/// </remarks>
internal static class SourceTree
{
    #region Non-Public Data Members

    private static readonly string[] Generated = ["bin", "obj"];

    #endregion

    #region Non-Public Properties/Methods

    private static IEnumerable<string> Under(string folder)
        => Directory
            .EnumerateFiles(Path.Combine(RepositoryRoot.Find(), folder), "*.cs", SearchOption.AllDirectories)
            .Where(f => !Generated.Any(g =>
                f.Contains($"{Path.DirectorySeparatorChar}{g}{Path.DirectorySeparatorChar}", StringComparison.Ordinal)));

    #endregion

    #region Public Interface

    /// <summary>
    /// Every hand-written C# file under <c>src/</c>.
    /// </summary>
    /// <returns>Absolute paths, excluding build output.</returns>
    public static IEnumerable<string> ProductionFiles()
        => Under("src");

    /// <summary>
    /// Every hand-written C# file under <c>tests/</c>.
    /// </summary>
    /// <returns>Absolute paths, excluding build output.</returns>
    public static IEnumerable<string> TestFiles()
        => Under("tests");

    #endregion
}
