using System.Globalization;
using System.Text;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// Generates <c>docs/reference/supported-standards.md</c> from the catalogues, and fails when the committed copy
/// has drifted from them.
/// </summary>
/// <remarks>
/// What this build validates and generates against is already stated by the code — the HL7 editions, the profile
/// and content-module catalogues, and what <see cref="Hl7MessageStructures.GeneratableTypesFor"/> offers each
/// target. A hand-written list would be a second copy that drifts silently the first time a profile lands, so the
/// file is regenerated on a mismatch and the fix is a commit rather than an edit: the shape the conformance suite's
/// traceability matrix already has.
/// </remarks>
public class SupportedStandardsDocTests
{
    #region Non-Public Data Members

    private const string DocPath = "docs/reference/supported-standards.md";

    // Set by check.ps1's mutation group for the Stryker child process, which the test host inherits.
    private const string LockVariable = "SYNAPTICLENS_GENERATED_DOCS_READONLY";

    #endregion

    #region Non-Public Properties/Methods

    private static string DomainName(IheDomain domain)
        => domain switch
        {
            IheDomain.IheIti => "IHE IT Infrastructure (ITI)",
            IheDomain.IhePcd => "IHE Devices (DEV), Patient Care Devices",
            _ => throw new NotSupportedException($"No display name for IHE domain {domain}."),
        };

    private static string Codes(IEnumerable<string>? items, string whenEmpty)
    {
        string[] all = [.. items ?? []];
        return all.Length == 0 ? whenEmpty : string.Join(", ", all.Select(i => $"`{i}`"));
    }

    private static string Wire(Hl7Version version)
        => new Hl7Standard(version, []).VersionWireValue;

    private static string BuildDoc()
    {
        StringBuilder sb = new();
        sb.Append("# Supported standards\n\n");
        sb.Append("<!-- GENERATED FILE — do not edit by hand.\n");
        sb.Append("     Produced from the profile and content-module catalogues by SynapticLens.Hl7.Core.Tests.\n");
        sb.Append("     Run `dotnet test tests/SynapticLens.Hl7.Core.Tests` to regenerate. -->\n\n");
        sb.Append("What this build validates and generates against, read from the code rather than written beside it:\n");
        sb.Append("the HL7 editions it embeds, the IHE profiles it implements, and the content modules those profiles\n");
        sb.Append("admit. **Every profile listed is validated** when selected as a conformance target; the **Generates**\n");
        sb.Append("column says which of its message types the Generator can also synthesise, and a profile it cannot\n");
        sb.Append("synthesise for is validate-only. The transports and their framing are specified in\n");
        sb.Append("[spec-conformance.md](spec-conformance.md), §5.\n\n");

        sb.Append("## HL7 v2 editions\n\n");
        sb.Append("| Edition | MSH-12 | Generatable with no profile applied |\n");
        sb.Append("|---|---|---|\n");
        foreach (Hl7Version version in Enum.GetValues<Hl7Version>())
        {
            string generatable = Codes(Hl7MessageStructures.GeneratableTypesFor(new Hl7Standard(version, [])), "none");
            sb.Append(CultureInfo.InvariantCulture, $"| HL7 v{Wire(version)} | `{Wire(version)}` | {generatable} |\n");
        }

        sb.Append("\n## IHE profiles\n\n");
        sb.Append("| Profile | Id | Domain | Builds on | Transactions | Message types | HL7 version | Sourced from | Generates |\n");
        sb.Append("|---|---|---|---|---|---|---|---|---|\n");
        foreach (IheProfileInfo profile in IheProfileCatalogue.Known)
        {
            bool isLayer = profile.MessageTypes is null;
            string transactions = isLayer
                ? "— (a common layer over whatever message it is applied to)"
                : Codes(profile.Transactions, "—");
            string version = profile.DefinedOverVersion is Hl7Version over ? $"v{Wire(over)}" : "any";
            string generates = isLayer
                ? "—"
                : Codes(
                    Hl7MessageStructures.GeneratableTypesFor(new Hl7Standard(
                        profile.DefinedOverVersion ?? Hl7Version.V26, [new AppliedProfile(profile.Id)])),
                    "validate only");

            sb.Append(CultureInfo.InvariantCulture, $"| {profile.DisplayName} | `{profile.Id}` | {DomainName(profile.Domain)} ");
            sb.Append(CultureInfo.InvariantCulture, $"| {Codes(profile.Requires, "—")} | {transactions} ");
            sb.Append(CultureInfo.InvariantCulture, $"| {Codes(profile.MessageTypes, "—")} | {version} ");
            sb.Append(CultureInfo.InvariantCulture, $"| {profile.TfRevision ?? "—"} | {generates} |\n");
        }

        sb.Append("\n## Content modules\n\n");
        sb.Append("| Module | Id | Applies within | Sourced from |\n");
        sb.Append("|---|---|---|---|\n");
        foreach (IheContentModuleInfo module in IheContentModuleCatalogue.Known)
        {
            sb.Append(CultureInfo.InvariantCulture, $"| {module.DisplayName} | `{module.Id}` ");
            sb.Append(CultureInfo.InvariantCulture, $"| {Codes(module.AppliesWithin, "—")} | {module.TfRevision} |\n");
        }

        return sb.ToString();
    }

    /// <summary>
    /// Brings the committed file back in step with the catalogues, unless generated files are locked.
    /// </summary>
    /// <remarks>
    /// **Rewriting is right locally and wrong under a mutant.** A drifted file is normally regenerated so the
    /// fix is a commit rather than a hand-edit — but a mutation run makes the rendered output differ *because
    /// the catalogue is mutated*, so the rewrite lands a mutant's output in a tracked document and every step
    /// stays green. `check.ps1` sets <see cref="LockVariable"/> around Stryker for exactly that window.
    /// <para>
    /// A variable this repository owns, deliberately, rather than one of Stryker's own: a lockout keyed on
    /// another tool's internals stops working the day that tool renames something, and says nothing when it
    /// does. `check.ps1` also compares tracked files before and after the run, which is what guards this.
    /// </para>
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

    #region Test Methods

    /// <summary>
    /// The committed list matches what the catalogues state, and is rewritten when it does not.
    /// </summary>
    [Fact]
    public void TheSupportedStandardsDocIsUpToDate()
    {
        string path = Path.Combine(RepositoryRoot.Find(), DocPath);
        string expected = BuildDoc();
        string? actual = File.Exists(path)
            ? File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal)
            : null;

        if (actual == expected)
        {
            return;
        }

        Assert.Fail(RewriteUnlessLocked(path, expected)
            ? $"{DocPath} was out of date and has been regenerated. Review the diff and commit it — it is generated "
                + "from the catalogues, so never hand-edit it."
            : $"{DocPath} is out of date and was left alone because {LockVariable} is set. Under a mutation run "
                + "the difference is the mutant, not the catalogues, so rewriting it would commit a mutant's output.");
    }

    /// <summary>
    /// While generated files are locked, a drifted file is reported and left byte-identical.
    /// </summary>
    /// <remarks>
    /// Both halves, because only the pair is discriminating: a helper that never writes satisfies the locked
    /// case, and the unlocked case is what says the regeneration everyone relies on still happens.
    /// </remarks>
    [Fact]
    public void ADriftedDocIsRewrittenOnlyWhileGeneratedFilesAreUnlocked()
    {
        string path = Path.Combine(Path.GetTempPath(), $"supported-standards-{Guid.NewGuid():N}.md");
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

    /// <summary>
    /// Every edition, profile and content module the build knows appears in the list.
    /// </summary>
    /// <remarks>
    /// Pinned against the rendered text rather than the file, so a generator that silently skipped an entry fails
    /// here even on the run that regenerates the file to match it.
    /// </remarks>
    [Fact]
    public void TheListNamesEveryEditionProfileAndModule()
    {
        string doc = BuildDoc();

        Assert.All(Enum.GetValues<Hl7Version>(), v => Assert.Contains($"`{Wire(v)}`", doc, StringComparison.Ordinal));
        Assert.All(IheProfileCatalogue.Known, p => Assert.Contains($"| `{p.Id}` |", doc, StringComparison.Ordinal));
        Assert.All(
            IheContentModuleCatalogue.Known, m => Assert.Contains($"| `{m.Id}` |", doc, StringComparison.Ordinal));
    }

    /// <summary>
    /// A profile's row says what it can generate, and says "validate only" where it can generate nothing.
    /// </summary>
    /// <remarks>
    /// Independent literals, not the offering read back: DEC's single transaction is modelled; ACM's second is not;
    /// IDCO publishes DEC's message type and is modelled beside it; PIV's order is modelled and its response is
    /// not; PCIM publishes that type too and is withheld from it, and MEMDMC's message has no structure at all.
    /// </remarks>
    [Theory]
    [InlineData("pcd-dec", "`ORU^R01`")]
    [InlineData("pcd-acm", "`ORU^R40`")]
    [InlineData("pcd-ipec", "`ORU^R42`")]
    [InlineData("pcd-idco", "`ORU^R01`")]
    [InlineData("pcd-piv", "`RGV^O15`")]
    [InlineData("pcd-pcim", "validate only")]
    [InlineData("pcd-memdmc", "validate only")]
    public void AProfileRowSaysWhatItGenerates(string id, string generates)
    {
        string row = BuildDoc().Split('\n').Single(l => l.Contains($"| `{id}` |", StringComparison.Ordinal));

        Assert.EndsWith($"| {generates} |", row, StringComparison.Ordinal);
    }

    #endregion
}
