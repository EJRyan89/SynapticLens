namespace SynapticLens.TestSupport;

/// <summary>
/// Locates the repository root from the test binaries, for checks that must read source rather than metadata.
/// </summary>
/// <remarks>
/// This walk-up existed in three places with byte-identical bodies, down to the exception message. A compiled
/// assembly records types, not the files they were declared in, so any rule about *files* — which file a type
/// lives in, what a file is named, what a source line says — has to read the tree, and every such rule needs to
/// find the tree first.
/// </remarks>
public static class RepositoryRoot
{
    #region Non-Public Data Members

    private const string SolutionFile = "SynapticLens.slnx";

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Walks up from the test binaries to the directory holding the solution file.
    /// </summary>
    /// <returns>The absolute path of the repository root.</returns>
    /// <exception cref="InvalidOperationException">The solution file was not found in any parent directory.</exception>
    public static string Find()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, SolutionFile)))
        {
            dir = dir.Parent;
        }

        return dir?.FullName
            ?? throw new InvalidOperationException($"Could not locate the repository root ({SolutionFile}).");
    }

    #endregion
}
