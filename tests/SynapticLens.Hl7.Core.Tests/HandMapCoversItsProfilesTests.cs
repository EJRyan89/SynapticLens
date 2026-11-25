namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// Where a message type has both a hand-maintained structure entry and an imported conformance profile, the entry
/// must require at least what the profile does.
/// </summary>
/// <remarks>
/// The two exist for different jobs and neither replaces the other. A profile's <c>RequiredSegments</c> is a
/// deliberately conservative <em>floor</em> — only segments required at a position whose enclosing groups are all
/// themselves required, because deciding the rest needs group instances this build does not resolve. So DEC's
/// floor is MSH and OBR, and ACM's is MSH alone: an ORU^R01 with no patient and no observation clears the first,
/// and an alert containing no alert clears the second. <see cref="Hl7MessageStructures"/> is what makes a
/// generated message worth sending, and it is correspondingly stricter.
/// <para>
/// This pins the relationship between them, in the one direction that can break: the map may require more than
/// the profile, never less. <b>It is close to vacuous today</b> — both current entries clear their floor with room
/// to spare — and that is expected. Its value is prospective: a re-imported profile that starts requiring a
/// segment the generator would not emit fails here, at build time, rather than in the Generator tab. What
/// evidences the current entries are *right* is the exhaustive offering oracle in the generator suite, not this.
/// </para>
/// </remarks>
public class HandMapCoversItsProfilesTests
{
    #region Non-Public Data Members

    // Every message carries one, so the hand map never lists it and a profile requiring it says nothing new.
    private const string ImplicitSegment = "MSH";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The <c>CODE^EVENT</c> key the structure map is indexed by, from a profile's qualified message type.
    /// </summary>
    private static string StructureKeyOf(string qualifiedMessageType)
    {
        string[] parts = qualifiedMessageType.Split('^');
        return parts.Length >= 2 ? $"{parts[0]}^{parts[1]}" : qualifiedMessageType;
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void AStructureEntryRequiresAtLeastWhatItsProfileDoes()
    {
        List<string> shortfalls = [];

        foreach (IheMessageProfile profile in IheMessageProfiles.All)
        {
            string key = StructureKeyOf(profile.MessageType);
            IReadOnlyList<string>? mapped = Hl7MessageStructures.RequiredSegments(key);
            if (mapped is null)
            {
                // No entry means the type is not generated at all, so there is nothing to fall short of. ACM's
                // ORA^R41 is this case today.
                continue;
            }

            string[] missing =
            [
                .. profile.RequiredSegments
                    .Where(s => !string.Equals(s, ImplicitSegment, StringComparison.Ordinal))
                    .Where(s => !mapped.Contains(s, StringComparer.Ordinal))
                    .Order(StringComparer.Ordinal),
            ];

            if (missing.Length > 0)
            {
                shortfalls.Add($"{profile.ProfileId}/{profile.MessageType} requires {string.Join(", ", missing)}, "
                    + $"which the structure entry for {key} does not.");
            }
        }

        Assert.Empty(shortfalls);
    }

    /// <summary>
    /// The guard above is only meaningful if it actually compared something.
    /// </summary>
    /// <remarks>
    /// Every clause in it skips rather than fails — an unembedded profile, a type with no entry — so a change
    /// that stopped the two lining up at all would leave it passing while checking nothing.
    /// </remarks>
    [Fact]
    public void AtLeastOneProfileIsComparedAgainstAStructureEntry()
    {
        int compared = IheMessageProfiles.All.Count(
            p => Hl7MessageStructures.RequiredSegments(StructureKeyOf(p.MessageType)) is not null);

        Assert.True(compared > 0, "No embedded profile shares a message type with the structure map, so the "
            + "superset guard compares nothing.");
    }

    #endregion
}
