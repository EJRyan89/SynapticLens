using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// A message that leaves MSH-9.3 out finds its embedded profile exactly where that profile admits the spelling.
/// </summary>
/// <remarks>
/// Embedded profiles are keyed by the qualified type they are published for, so an exact-key lookup matches a
/// two-component MSH-9 to none of them — which is right for a profile requiring MSH-9.3, where the MSH-9 pin is
/// the rule that reports the omission, and wrong for one that permits it: IHE PIX's feed admits
/// <c>ADT^A01</c>, and such a message would pass with none of the feed's usage checked.
/// <para>
/// Both directions range over the catalogue, so a profile added with either kind of spelling is covered the day
/// it lands. The catalogue's own list is the right oracle here: it is read from each profile's MSH-9.3 usage, and
/// the lookup must agree with it rather than decide afresh.
/// </para>
/// </remarks>
public class UnqualifiedMessageTypeLookupTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    private static IEnumerable<(IheProfileInfo Profile, string Type)> ListedTypes()
        => IheProfileCatalogue.Known
            .Where(p => p.MessageTypes is { Count: > 0 })
            .SelectMany(p => p.MessageTypes!.Select(t => (p, t)));

    #endregion

    #region Public Interface

    /// <summary>
    /// Every (profile, two-component type) the profile lists, where the profile embeds a resource for that type.
    /// </summary>
    public static TheoryData<string, string> AdmittedUnqualifiedSpellings()
    {
        TheoryData<string, string> rows = [];
        foreach ((IheProfileInfo profile, string type) in ListedTypes().Where(e => e.Type.Split('^').Length == 2))
        {
            if (IheMessageProfiles.FindAll(profile.Id, profile.MessageTypes!.First(t => t.StartsWith(type + "^", StringComparison.Ordinal))).Count > 0)
            {
                rows.Add(profile.Id, type);
            }
        }

        return rows;
    }

    /// <summary>
    /// Every (profile, two-component type) where the profile lists only the qualified form.
    /// </summary>
    public static TheoryData<string, string> UnadmittedUnqualifiedSpellings()
    {
        TheoryData<string, string> rows = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach ((IheProfileInfo profile, string type) in ListedTypes())
        {
            string[] parts = type.Split('^');
            string unqualified = $"{parts[0]}^{parts[1]}";
            if (parts.Length == 3
                && !profile.MessageTypes!.Contains(unqualified, StringComparer.Ordinal)
                && IheMessageProfiles.FindAll(profile.Id, type).Count > 0
                && seen.Add($"{profile.Id}|{unqualified}"))
            {
                rows.Add(profile.Id, unqualified);
            }
        }

        return rows;
    }

    #endregion

    #region Test Methods

    [Theory]
    [MemberData(nameof(AdmittedUnqualifiedSpellings))]
    public void AnAdmittedUnqualifiedSpellingFindsTheProfileItsQualifiedFormDoes(string profileId, string type)
    {
        string qualified = IheProfileCatalogue.Find(profileId)!.MessageTypes!
            .First(t => t.StartsWith(type + "^", StringComparison.Ordinal));

        Assert.Equal(
            IheMessageProfiles.FindAll(profileId, qualified).Select(p => p.MessageType),
            IheMessageProfiles.FindAll(profileId, type).Select(p => p.MessageType));
    }

    [Theory]
    [MemberData(nameof(UnadmittedUnqualifiedSpellings))]
    public void AnUnadmittedUnqualifiedSpellingFindsNoProfile(string profileId, string type)
        => Assert.Empty(IheMessageProfiles.FindAll(profileId, type));

    /// <summary>
    /// The theory above has rows, so it is not passing over nothing — the PIX feed and its acknowledgement are
    /// the admitted spellings today.
    /// </summary>
    [Fact]
    public void ThePixFeedIsAmongTheAdmittedSpellings()
    {
        string[] rows = [.. AdmittedUnqualifiedSpellings().Select(r => $"{r[0]}|{r[1]}")];

        Assert.Contains("iti-pix|ADT^A01", rows);
        Assert.Contains("iti-pix|ACK^A01", rows);
    }

    #endregion
}
