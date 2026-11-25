using System.Globalization;
using System.Reflection;
using System.Text;
using SynapticLens.Conformance.Tests.Common;

namespace SynapticLens.Conformance.Tests;

/// <summary>
/// Guards the traceability between the requirement catalogue and the tests that enforce it, and regenerates the
/// stakeholder-facing matrix. These are the tests that make a conformance claim checkable rather than asserted:
/// an unenforced requirement, an orphaned reference, or a stale matrix all fail the build.
/// </summary>
public class TraceabilityTests
{
    #region Non-Public Data Members

    private const string MatrixPath = "docs/reference/conformance-traceability.md";

    // Set by check.ps1's mutation group for the Stryker child process, which the test host inherits. Its own
    // copy rather than a shared one, for the reason RepoLayout is its own: this suite stays self-contained.
    private const string LockVariable = "SYNAPTICLENS_GENERATED_DOCS_READONLY";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Every test method in this assembly carrying at least one <see cref="RequirementAttribute"/>, paired with
    /// the ids it declares.
    /// </summary>
    private static IReadOnlyList<(string TestName, string RequirementId)> EnforcingTests()
    {
        List<(string, string)> found = [];
        foreach (Type type in typeof(TraceabilityTests).Assembly.GetTypes())
        {
            foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                foreach (RequirementAttribute attr in method.GetCustomAttributes<RequirementAttribute>())
                {
                    found.Add(($"{type.Name}.{method.Name}", attr.Id));
                }
            }
        }

        return found;
    }

    private static string BuildMatrix()
    {
        ILookup<string, string> byRequirement = EnforcingTests().ToLookup(t => t.RequirementId, t => t.TestName);

        StringBuilder sb = new();
        sb.Append("# Conformance traceability matrix\n\n");
        sb.Append("<!-- GENERATED FILE — do not edit by hand.\n");
        sb.Append("     Produced from the requirement catalogue by SynapticLens.Conformance.Tests.\n");
        sb.Append("     Run `dotnet test tests/SynapticLens.Conformance.Tests` to regenerate. -->\n\n");
        sb.Append("Every requirement SynapticLens claims, in plain English, the standard it traces to, and the test\n");
        sb.Append("that proves it. A requirement cannot appear here without an enforcing test and a cited authority —\n");
        sb.Append("the suite fails the build if one is missing, if a test cites an id that doesn't exist, or if this\n");
        sb.Append("file is out of date. So the mapping below is generated evidence, not a hand-maintained claim.\n\n");
        sb.Append("**How to read it.** Each row is a guarantee. The **Source** column is the authority that requires\n");
        sb.Append("it: an external standard (IHE / HL7), or _SynapticLens design_ where the behaviour is our own\n");
        sb.Append("choice rather than an external mandate. The **§** headings below are areas of *our* conformance\n");
        sb.Append("spec used only to organise the table — they are not clauses of any standard; the real citation is\n");
        sb.Append("in the Source column. If a guarantee ever stops holding, the named test fails and the build stops.\n\n");

        foreach (IGrouping<string, ConformanceRequirement> section in ConformanceRequirements.All.GroupBy(r => r.Section).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            // InvariantCulture: this file is generated evidence — its bytes must not depend on the machine locale.
            sb.Append(CultureInfo.InvariantCulture, $"## {section.Key} (SynapticLens spec area)\n\n");
            sb.Append("| Guarantee | Source | Requirement id | Enforced by |\n");
            sb.Append("|---|---|---|---|\n");
            foreach (ConformanceRequirement requirement in section)
            {
                string tests = string.Join("<br>", byRequirement[requirement.Id].OrderBy(t => t, StringComparer.Ordinal));
                sb.Append(CultureInfo.InvariantCulture, $"| {requirement.Statement} | {SourceCell(requirement.Source)} | `{requirement.Id}` | {tests} |\n");
            }

            sb.Append('\n');
        }

        int testCount = EnforcingTests().Select(t => t.TestName).Distinct(StringComparer.Ordinal).Count();
        int external = ConformanceRequirements.All.Count(r => r.Source.IsExternal);
        int internalDesign = ConformanceRequirements.All.Count - external;
        sb.Append(CultureInfo.InvariantCulture, $"---\n\n_{ConformanceRequirements.All.Count} requirements ");
        sb.Append(CultureInfo.InvariantCulture, $"({external} traced to an external standard, {internalDesign} internal design decisions), ");
        sb.Append(CultureInfo.InvariantCulture, $"{testCount} enforcing tests._\n");
        return sb.ToString();
    }

    /// <summary>
    /// Renders a source as a matrix cell: a link for a public standard, italic for an internal decision.
    /// </summary>
    private static string SourceCell(RequirementSource source)
    {
        if (!source.IsExternal)
        {
            return "_SynapticLens design_";
        }

        string label = $"{source.Authority} {source.Citation}";
        return string.IsNullOrWhiteSpace(source.Url) ? label : $"[{label}]({source.Url})";
    }

    /// <summary>
    /// Brings the committed matrix back in step with the catalogue, unless generated files are locked.
    /// </summary>
    /// <remarks>
    /// **Rewriting is right locally and wrong under a mutant.** A mutation run makes the rendered output differ
    /// *because the catalogue is mutated*, so the rewrite would land a mutant's output in tracked evidence with
    /// every step green. `check.ps1` sets <see cref="LockVariable"/> around Stryker for that window, and
    /// compares tracked files before and after the run, which is what guards this.
    /// </remarks>
    private static bool RewriteUnlessLocked(string path, string expected)
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(LockVariable)))
        {
            return false;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, expected);
        return true;
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void EveryRequirementHasAtLeastOneEnforcingTest()
    {
        HashSet<string> enforced = [.. EnforcingTests().Select(t => t.RequirementId)];
        string[] unenforced = [.. ConformanceRequirements.All.Select(r => r.Id).Where(id => !enforced.Contains(id))];

        Assert.True(
            unenforced.Length == 0,
            $"These requirements are claimed but nothing enforces them — a claim is only as good as the test that "
                + $"would fail without it. Add a test with [Requirement(...)], or remove the claim: {string.Join(", ", unenforced)}");
    }

    [Fact]
    public void EveryRequirementReferenceExistsInTheCatalogue()
    {
        HashSet<string> catalogued = [.. ConformanceRequirements.All.Select(r => r.Id)];
        string[] orphans =
        [
            .. EnforcingTests()
                .Where(t => !catalogued.Contains(t.RequirementId))
                .Select(t => $"{t.TestName} -> '{t.RequirementId}'"),
        ];

        Assert.True(
            orphans.Length == 0,
            $"These tests cite a requirement id that isn't in the catalogue (typo, or a requirement that was "
                + $"removed): {string.Join(", ", orphans)}");
    }

    [Fact]
    public void RequirementIdsAreUnique()
    {
        string[] duplicates =
        [
            .. ConformanceRequirements.All
                .GroupBy(r => r.Id, StringComparer.Ordinal)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key),
        ];

        Assert.True(duplicates.Length == 0, $"Duplicate requirement ids: {string.Join(", ", duplicates)}");
    }

    [Fact]
    public void TraceabilityMatrixIsUpToDate()
    {
        // RepoLayout.Root() sits in this same project and does exactly this; a private second copy here was
        // duplication with no upside, and the shared-helper rules would not have caught it (both were inside the
        // conformance suite, which is deliberately self-contained).
        string path = Path.Combine(RepoLayout.Root(), MatrixPath);
        string expected = BuildMatrix();
        string? actual = File.Exists(path) ? File.ReadAllText(path).Replace("\r\n", "\n") : null;

        if (actual == expected)
        {
            return;
        }

        // Regenerate so the fix is a commit rather than hand-editing — same shape as the openapi.json drift gate.
        Assert.Fail(RewriteUnlessLocked(path, expected)
            ? $"The traceability matrix was out of date and has been regenerated at {MatrixPath}. Review the diff "
                + "and commit it. (This is generated evidence — never hand-edit it.)"
            : $"The traceability matrix at {MatrixPath} is out of date and was left alone because {LockVariable} "
                + "is set. Under a mutation run the difference is the mutant, not the catalogue.");
    }

    /// <summary>
    /// While generated files are locked, a drifted matrix is reported and left byte-identical.
    /// </summary>
    /// <remarks>
    /// Both halves, because only the pair is discriminating: a helper that never writes satisfies the locked
    /// case, and the unlocked case is what says the regeneration everyone relies on still happens.
    /// </remarks>
    [Fact]
    public void ADriftedMatrixIsRewrittenOnlyWhileGeneratedFilesAreUnlocked()
    {
        string path = Path.Combine(Path.GetTempPath(), $"conformance-traceability-{Guid.NewGuid():N}.md");
        string? restore = Environment.GetEnvironmentVariable(LockVariable);
        try
        {
            File.WriteAllText(path, "stale");

            Environment.SetEnvironmentVariable(LockVariable, "1");
            Assert.False(RewriteUnlessLocked(path, "fresh"));
            Assert.Equal("stale", File.ReadAllText(path));

            Environment.SetEnvironmentVariable(LockVariable, null);
            Assert.True(RewriteUnlessLocked(path, "fresh"));
            Assert.Equal("fresh", File.ReadAllText(path));
        }
        finally
        {
            Environment.SetEnvironmentVariable(LockVariable, restore);
            File.Delete(path);
        }
    }

    #endregion
}
