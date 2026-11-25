using System.Text.RegularExpressions;
using SynapticLens.TestSupport;

namespace SynapticLens.Architecture.Tests;

/// <summary>
/// Every IHE profile stored under <c>standards/gazelle-iti-profiles/</c> is licensed, and each generated provenance
/// file says how.
/// </summary>
/// <remarks>
/// Most of these profiles carry IHE's Apache-2.0 notice in their header. Twenty-seven carry an unfilled template
/// instead, and are redistributed on a decision rather than a grant, which <c>docs/reference/licence-basis.md</c>
/// states. The importer refuses a header that is neither, but it only runs when someone imports; this is what
/// holds the decision to exactly the files it was taken about, so a new unlicensed profile cannot arrive under its
/// cover, and a provenance file cannot claim a notice its source does not carry.
/// <para>
/// The placeholder files are listed as literals rather than derived from the headers: derived, the list would
/// agree with whatever was committed, which is the one thing it exists to question.
/// </para>
/// </remarks>
public partial class GazelleProfilesStateTheirLicenceTests
{
    #region Non-Public Data Members

    private const string SourceDirectory = "standards/gazelle-iti-profiles";
    private const string ProvenanceDirectory = "src/SynapticLens.Hl7.Core/Resources/ihe-profiles";
    private const string Decision = "docs/reference/licence-basis.md";

    // The profiles the licence basis covers: every [ITI-31] ADT profile but A01, A05, A10 and A38.
    private static readonly string[] CoveredByTheDecision =
    [
        "iti-pam-encounter-ITI-31-ADT_A02-Profile.xml", "iti-pam-encounter-ITI-31-ADT_A03-Profile.xml",
        "iti-pam-encounter-ITI-31-ADT_A04-Profile.xml", "iti-pam-encounter-ITI-31-ADT_A06-Profile.xml",
        "iti-pam-encounter-ITI-31-ADT_A07-Profile.xml", "iti-pam-encounter-ITI-31-ADT_A08-Profile.xml",
        "iti-pam-encounter-ITI-31-ADT_A09-Profile.xml", "iti-pam-encounter-ITI-31-ADT_A11-Profile.xml",
        "iti-pam-encounter-ITI-31-ADT_A12-Profile.xml", "iti-pam-encounter-ITI-31-ADT_A13-Profile.xml",
        "iti-pam-encounter-ITI-31-ADT_A14-Profile.xml", "iti-pam-encounter-ITI-31-ADT_A15-Profile.xml",
        "iti-pam-encounter-ITI-31-ADT_A16-Profile.xml", "iti-pam-encounter-ITI-31-ADT_A21-Profile.xml",
        "iti-pam-encounter-ITI-31-ADT_A22-Profile.xml", "iti-pam-encounter-ITI-31-ADT_A25-Profile.xml",
        "iti-pam-encounter-ITI-31-ADT_A26-Profile.xml", "iti-pam-encounter-ITI-31-ADT_A27-Profile.xml",
        "iti-pam-encounter-ITI-31-ADT_A32-Profile.xml", "iti-pam-encounter-ITI-31-ADT_A33-Profile.xml",
        "iti-pam-encounter-ITI-31-ADT_A40-Profile.xml", "iti-pam-encounter-ITI-31-ADT_A44-Profile.xml",
        "iti-pam-encounter-ITI-31-ADT_A52-Profile.xml", "iti-pam-encounter-ITI-31-ADT_A53-Profile.xml",
        "iti-pam-encounter-ITI-31-ADT_A54-Profile.xml", "iti-pam-encounter-ITI-31-ADT_A55-Profile.xml",
        "iti-pam-encounter-ITI-31-ADT_Z99-Profile.xml",
    ];

    #endregion

    #region Non-Public Properties/Methods

    [GeneratedRegex(@"Licensed\s+under\s+the\s+Apache\s+License,\s+Version\s+2\.0")]
    private static partial Regex ApacheNotice();

    [GeneratedRegex(@"\| Source file \| `standards/gazelle-iti-profiles/(?<name>[^`]+)` \|")]
    private static partial Regex ProvenanceSource();

    private static string Repo(string relative)
        => Path.Combine(RepositoryRoot.Find(), relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>
    /// The comment preceding the profile's root element, which is where each publisher states its terms.
    /// </summary>
    private static string HeaderOf(string path)
    {
        string xml = File.ReadAllText(path);
        int root = xml.IndexOf("<HL7v2xConformanceProfile", StringComparison.Ordinal);
        return root < 0 ? xml : xml[..root];
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void EveryStoredProfileIsLicensedOrCoveredByTheDecision()
    {
        List<string> placeholders = [];
        List<string> unlicensed = [];
        foreach (string path in Directory.EnumerateFiles(Repo(SourceDirectory), "*-Profile.xml"))
        {
            string header = HeaderOf(path);
            if (ApacheNotice().IsMatch(header))
            {
                continue;
            }

            if (header.Contains("PLACE_HERE_LICENCE_TEXT", StringComparison.Ordinal))
            {
                placeholders.Add(Path.GetFileName(path));
                continue;
            }

            unlicensed.Add(Path.GetFileName(path));
        }

        Assert.Empty(unlicensed);
        Assert.Equal(CoveredByTheDecision.Order(StringComparer.Ordinal), placeholders.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void EveryProvenanceFileStatesTheLicenceItsSourceActuallyCarries()
    {
        int read = 0;
        List<string> wrong = [];
        foreach (string path in Directory.EnumerateFiles(Repo(ProvenanceDirectory), "iti-*.provenance.md"))
        {
            string provenance = File.ReadAllText(path);
            Match source = ProvenanceSource().Match(provenance);
            if (!source.Success)
            {
                continue;
            }

            read++;
            bool covered = CoveredByTheDecision.Contains(source.Groups["name"].Value, StringComparer.Ordinal);
            bool citesDecision = provenance.Contains(Decision, StringComparison.Ordinal);
            bool claimsHeaderNotice = provenance.Contains("the notice each profile carries", StringComparison.Ordinal);
            if (covered != citesDecision || covered == claimsHeaderNotice)
            {
                wrong.Add(Path.GetFileName(path));
            }
        }

        Assert.Empty(wrong);

        // Guards the degenerate pass: a pattern that matches no provenance file has nothing wrong in it.
        Assert.True(read >= CoveredByTheDecision.Length, $"Only {read} provenance files named a Gazelle source.");
    }

    [Fact]
    public void TheDecisionTheseFilesCiteExists()
        => Assert.True(File.Exists(Repo(Decision)), $"{Decision} is gone, but 27 provenance files cite it.");

    #endregion
}
