namespace SynapticLens.Conformance.Tests.Common;

/// <summary>
/// Locates repository files from the test binaries, for the checks that must read source rather than metadata.
/// </summary>
/// <remarks>
/// <b>Deliberately duplicated</b> with <c>RepositoryRoot</c> in <c>SynapticLens.TestSupport</c>, which the unit
/// suites share. This suite stays self-contained for the reason
/// <see cref="SuiteRulesTests.TheSuiteDoesNotBorrowFixturesFromTheUnitSuites"/> gives, so the ten duplicated
/// lines are the price of the evidence not moving underneath it.
/// </remarks>
internal static class RepoLayout
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Walks up from the test binaries to the directory holding the solution file.
    /// </summary>
    public static string Root()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SynapticLens.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName
            ?? throw new InvalidOperationException("Could not locate the repository root (SynapticLens.slnx).");
    }

    /// <summary>
    /// This suite's own project file. Read as text because an unused <c>PackageReference</c> never reaches the
    /// compiled assembly's metadata — so a reference-based check silently passes on a package nobody has used yet.
    /// </summary>
    public static string ConformanceProjectFile()
        => Path.Combine(Root(), "tests", "SynapticLens.Conformance.Tests", "SynapticLens.Conformance.Tests.csproj");

    #endregion
}
