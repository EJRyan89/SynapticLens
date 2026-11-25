using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// Which catalogued profiles pin the acknowledgement fields MSH-15 and MSH-16 by hand, and which leave them to
/// their imported profile.
/// </summary>
/// <remarks>
/// The companion of <see cref="ProfileMessageTypePinTests"/>, and separate from it on purpose: MSH-9's pin is
/// derived from the catalogue for every profile stating transactions, while the acknowledgement pins are a
/// decision taken profile by profile. So this pins the decisions, as literals, rather than a rule.
/// <para>
/// <b>Absence is half of what is pinned.</b> IDCO, PIV, MEMDMC, MEMLS and PCIM state their acknowledgement values
/// through their imported profiles, and PIV's own reference order carries MSH-16 = AL. Handing every profile the
/// AL/NE shape would reject what PIV publishes, and nothing else would notice — the imported constraints stand
/// the hand pin down for a message of the profile's own type, so the conformance suite never sees it speak.
/// </para>
/// <para>
/// <b>Both halves are asserted, because either alone passes a wrong pin.</b> Probing with the opposite of AL/NE
/// finds <em>which</em> fields are pinned but not what to — a pin permitting the wrong value still rejects the
/// probe. Probing with AL/NE itself is what catches that.
/// </para>
/// <para>
/// A foreign message type is what makes the hand pins observable. It matches no imported profile, so no
/// published constraint runs and the hand pin is the only rule left to report — the same reason
/// <see cref="ProfileMessageTypePinTests"/> probes with one.
/// </para>
/// <para>
/// Not covered here: ACM's per-transaction exception, where [PCD-04] leaves MSH-16 unpinned. That is App B.1's
/// requirement rather than our wiring, so <c>ValidationAcmConformanceTests</c> guards it and cites its source.
/// Under a foreign type ACM takes the pinned shape, which is what this asserts.
/// </para>
/// </remarks>
public class ProfileAcknowledgementPinTests
{
    #region Non-Public Data Members

    // No catalogued profile defines an ADT, so this is a foreign transaction to every one of them.
    private const string ForeignMessageType = "ADT^A01^ADT_A01";

    // Each profile stating transactions, and the acknowledgement fields it pins by hand. Written out rather than
    // read from the validator, so a changed decision fails here instead of being agreed with.
    private static readonly Dictionary<string, int[]> ExpectedAcknowledgementPins = new(StringComparer.Ordinal)
    {
        // App B.1 names [PCD-01], [PCD-04] and [PCD-05] in its MSH-15/16 statements, and these two profiles
        // define exactly those transactions.
        ["pcd-dec"] = [15, 16],
        ["pcd-acm"] = [15, 16],

        // App B.1 names no [PCD-10], and IPEC's imported profile states AL/NE itself (MSH_PCD10-15/-16).
        ["pcd-ipec"] = [],
        ["pcd-idco"] = [],
        ["pcd-piv"] = [],
        ["pcd-memdmc"] = [],
        ["pcd-memls"] = [],
        ["pcd-pcim"] = [],

        // IHE's ITI profiles state an acknowledgement *mode* — DynamicDef's AccAck and AppAck — and that is what
        // a sender requests rather than what a message must carry, so nothing is pinned from it. The profiles
        // publish no constraints either, so MSH-15/16 under these targets are the base standard's business.
        ["iti-pdq"] = [],
        ["iti-pix"] = [],
        ["iti-pam-identity"] = [],
        ["iti-pam-encounter"] = [],
    };

    #endregion

    #region Non-Public Properties/Methods

    private static IEnumerable<string> CataloguedProfilesStatingTransactions()
        => IheProfileCatalogue.Known.Where(p => p.MessageTypes is { Count: > 0 }).Select(p => p.Id);

    /// <summary>
    /// The acknowledgement fields a profile rejects, for a foreign message carrying the given accept and
    /// application acknowledgement types.
    /// </summary>
    private static int[] AcknowledgementFieldsRejectedUnder(string profileId, string accept, string application)
    {
        string raw =
            $"MSH|^~\\&|App|Fac|R|RF|20240101120000||{ForeignMessageType}|MSG1|P|2.6|||{accept}|{application}\r"
            + "EVN|A01|20240101120000\rPID|1||X";
        Hl7Standard target = new(Hl7Version.V26, [new AppliedProfile(profileId)]);

        return
        [
            .. new Hl7Validator(target).Validate(new Hl7Parser().Parse(raw))
                .Where(r => r.RuleName == "MSH-FieldValue" && r.FieldIndex is 15 or 16)
                .Select(r => r.FieldIndex.GetValueOrDefault())
                .Order(),
        ];
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// Every profile stating transactions of its own — the two common layers state none and are excluded.
    /// </summary>
    public static TheoryData<string> ProfilesStatingTransactions()
        => new([.. CataloguedProfilesStatingTransactions()]);

    #endregion

    #region Test Methods

    /// <summary>
    /// A profile rejects the opposite of AL/NE in exactly the fields its decision says it pins.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProfilesStatingTransactions))]
    public void AProfilePinsExactlyTheAcknowledgementFieldsItsDecisionStates(string profileId)
    {
        Assert.True(
            ExpectedAcknowledgementPins.TryGetValue(profileId, out int[]? expected),
            $"'{profileId}' states transactions but this test records no acknowledgement decision for it. Decide "
            + "whether App B.1 pins its MSH-15/16 or its imported profile states them, and record it here.");

        Assert.Equal(expected, AcknowledgementFieldsRejectedUnder(profileId, "NE", "AL"));
    }

    /// <summary>
    /// And AL/NE itself is accepted under every profile, so each pin permits the value it exists to require.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProfilesStatingTransactions))]
    public void TheAcknowledgementValuesAppendixB1StatesAreAcceptedUnderEveryProfile(string profileId)
        => Assert.Empty(AcknowledgementFieldsRejectedUnder(profileId, "AL", "NE"));

    /// <summary>
    /// Every recorded decision names a profile the catalogue still states transactions for.
    /// </summary>
    [Fact]
    public void EveryRecordedDecisionNamesACataloguedProfile()
        => Assert.Equal(
            CataloguedProfilesStatingTransactions().Order(StringComparer.Ordinal),
            ExpectedAcknowledgementPins.Keys.Order(StringComparer.Ordinal));

    #endregion
}
