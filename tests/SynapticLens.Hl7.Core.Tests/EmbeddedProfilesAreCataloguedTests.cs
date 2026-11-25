using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// An embedded conformance profile is only reachable if its id is one the catalogue knows.
/// </summary>
/// <remarks>
/// The two live in different places and are maintained by different acts: <see cref="IheMessageProfiles"/>
/// auto-discovers every embedded <c>ihe-profiles/*.json</c>, while <see cref="IheProfileCatalogue"/> is the
/// hand-written list of what a user may select. Nothing connects them, so they can disagree in silence — and
/// they did: <c>import-ihe-profile.mjs pcd-ipec …</c> wrote a resource under an id the catalogue had never heard
/// of, with no warning from the script and no failure anywhere. The profile loaded and was never found.
/// <para>
/// Checked in C# rather than taught to the importer: it is a fact about two C# data sources, and a Node script
/// parsing <c>IheProfileCatalogue.cs</c> to learn it would be the more brittle half of the pair.
/// </para>
/// </remarks>
public class EmbeddedProfilesAreCataloguedTests
{
    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void EveryEmbeddedProfileNamesACataloguedProfileId()
    {
        string[] uncatalogued =
        [
            .. IheMessageProfiles.All
                .Select(p => p.ProfileId)
                .Distinct(StringComparer.Ordinal)
                .Where(id => !IheProfileCatalogue.IsKnown(id))
                .Order(StringComparer.Ordinal),
        ];

        Assert.True(
            uncatalogued.Length == 0,
            $"embedded but not catalogued, so unreachable: {string.Join(", ", uncatalogued)}");
    }

    /// <summary>
    /// The resources actually loaded, so an empty set cannot pass the rule above by vacuity.
    /// </summary>
    [Fact]
    public void TheEmbeddedProfilesLoaded()
        => Assert.True(IheMessageProfiles.Count >= 4, $"only {IheMessageProfiles.Count} profiles loaded");

    /// <summary>
    /// Where one profile id publishes several profiles for one message type, a message can tell them apart.
    /// </summary>
    /// <remarks>
    /// PCIM does exactly that — [DEV-51] and [DEV-52] are both <c>ORU^R01^ORU_R01</c> — and the validator
    /// chooses between them by the profile identifier in MSH-21. Two that pin the same identifier, or neither
    /// that pins one, cannot be chosen between by any message, and resolution would fall back to whichever the
    /// resource enumeration happened to yield first.
    /// <para>
    /// <c>IheMessageProfiles.Load</c> refuses to build in that state, so this restates the same invariant over
    /// what actually shipped. Worth having as well as the throw: the throw fires only when the bad pair is
    /// embedded, and a reader of the resources folder has no other way to see the rule.
    /// </para>
    /// </remarks>
    [Fact]
    public void ProfilesSharingAMessageTypePinDistinctProfileIdentifiers()
    {
        foreach (IGrouping<(string ProfileId, string MessageType), IheMessageProfile> group in
            IheMessageProfiles.All.GroupBy(p => (p.ProfileId, p.MessageType)))
        {
            IheMessageProfile[] siblings = [.. group];
            if (siblings.Length == 1)
            {
                continue;
            }

            string[] identifiers =
            [
                .. siblings.Select(p => string.Join(
                    " | ",
                    p.Constraints.GetValueOrDefault(Hl7Segments.Msh)?
                        .Where(c => c.Description.Contains("MSH-21", StringComparison.Ordinal))
                        .Select(c => c.Description) ?? [])),
            ];

            Assert.Equal(
                siblings.Length,
                identifiers.Distinct(StringComparer.Ordinal).Count());
            Assert.DoesNotContain(string.Empty, identifiers);
        }
    }

    #endregion
}
