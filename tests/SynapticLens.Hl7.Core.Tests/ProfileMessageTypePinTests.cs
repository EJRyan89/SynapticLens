using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// Every catalogued profile that states its transactions actually pins MSH-9 to them.
/// </summary>
/// <remarks>
/// The pin is derived rather than wired: <c>Hl7Validator</c> builds one entry per catalogued profile stating
/// <c>IheProfileInfo.MessageTypes</c>, each pinning MSH-9 to exactly those. So what this guards is the
/// derivation — a filter that drops a profile, or a special case that hands one some other profile's values.
/// <para>
/// <b>Why the pin is needed at all.</b> A profile's imported constraints pin the message type themselves, but
/// those only run for a message the profile <em>matches</em> — so an <c>ADT^A01</c> under a target applying only
/// that profile finds no profile, runs no constraints and reports nothing unless the pin speaks. IDCO shipped
/// exactly that way while pins were wired by hand, and looked covered because its constraints were there.
/// </para>
/// <para>
/// Ranging over the catalogue rather than listing profiles is the whole point: a new profile is covered the
/// moment it is catalogued, which is the property the per-profile conformance tests cannot have. Those stay —
/// each cites the published constraints it comes from, and this one cites nothing because it is our own
/// discipline, which is the line <c>RequirementSource</c> draws and why this is a unit suite.
/// </para>
/// <para>
/// Deliberately narrower than the pins it guards. It says nothing about MSH-15 or MSH-16, because what those pin
/// varies per profile and per transaction — ACM leaves MSH-16 unpinned in [PCD-04] on purpose, and several
/// profiles leave both to their imported profile. <see cref="ProfileAcknowledgementPinTests"/> records those
/// decisions one by one.
/// </para>
/// </remarks>
public class ProfileMessageTypePinTests
{
    #region Non-Public Data Members

    // No catalogued profile defines a document notification, so this is a foreign transaction to every one of
    // them. Pick a probe from a family no profile is likely to claim: a type that merely happens to be unclaimed
    // stops being foreign the day a profile for it is catalogued, as an ADT did with IHE PIX's feed.
    private const string ForeignMessageType = "MDM^T02^MDM_T02";

    #endregion

    #region Non-Public Properties/Methods

    private static IReadOnlyList<ValidationResult> ValidateUnder(string profileId, string msgType)
    {
        string raw =
            $"MSH|^~\\&|App|Fac|R|RF|20240101120000||{msgType}|MSG1|P|2.6|||AL|NE\r"
            + "EVN|A01|20240101120000\rPID|1||X";
        Hl7Standard target = new(Hl7Version.V26, [new AppliedProfile(profileId)]);

        return new Hl7Validator(target).Validate(new Hl7Parser().Parse(raw));
    }

    private static bool RejectsMessageType(string profileId, string msgType)
        => ValidateUnder(profileId, msgType).Any(r => r.RuleName == "MSH-FieldValue" && r.FieldIndex == 9);

    /// <summary>
    /// Whether any rule reports MSH-9 as an Error — asserted without naming the rule, where more than one could
    /// legitimately own the finding and the property that matters is that the message is not let through.
    /// </summary>
    private static bool ReportsAnErrorAtMsh9(string profileId, string msgType)
        => ValidateUnder(profileId, msgType)
            .Any(r => r.Segment == Hl7Segments.Msh && r.FieldIndex == 9 && r.Severity == Severity.Error);

    /// <summary>
    /// Every qualified <c>CODE^EVENT^STRUCTURE</c> entry, per profile listing it.
    /// </summary>
    private static IEnumerable<(string ProfileId, string[] Parts)> QualifiedEntries()
        => IheProfileCatalogue.Known
            .Where(p => p.MessageTypes is { Count: > 0 })
            .SelectMany(p => p.MessageTypes!.Select(t => (p.Id, Parts: t.Split('^'))))
            .Where(e => e.Parts.Length == 3);

    #endregion

    #region Public Interface

    /// <summary>
    /// Every profile stating transactions of its own — the two common layers state none and are excluded.
    /// </summary>
    public static TheoryData<string> ProfilesStatingTransactions()
        => new([.. IheProfileCatalogue.Known.Where(p => p.MessageTypes is { Count: > 0 }).Select(p => p.Id)]);

    /// <summary>
    /// Every (profile, transaction some <em>other</em> profile states and this one does not) pair.
    /// </summary>
    public static TheoryData<string, string> ProfilesAgainstOtherProfilesTransactions()
    {
        // Acknowledgements are excluded, and that is about what an acknowledgement *is* rather than a
        // convenience: every transaction carries one, so it discriminates between no two profiles. A message
        // type of ACK is admitted under a PCD target by its published ACK profile's own MSH-9 constraint, which
        // stands the hand pin down, and under an ITI target by being listed among that profile's message types,
        // there being no constraints in that format to do the same job. Asserting that one profile rejects
        // another's acknowledgement would therefore be asserting a defect.
        string[] everyTransaction =
        [
            .. IheProfileCatalogue.Known
                .SelectMany(p => p.MessageTypes ?? [])
                .Where(t => !t.StartsWith("ACK^", StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal),
        ];

        TheoryData<string, string> pairs = [];
        foreach (IheProfileInfo profile in IheProfileCatalogue.Known.Where(p => p.MessageTypes is { Count: > 0 }))
        {
            foreach (string msgType in everyTransaction.Where(t => !profile.MessageTypes!.Contains(t)))
            {
                pairs.Add(profile.Id, msgType);
            }
        }

        return pairs;
    }

    /// <summary>
    /// Every (profile, <c>CODE^EVENT</c>) pair where the profile lists only the qualified spelling of that type.
    /// </summary>
    public static TheoryData<string, string> UnqualifiedSpellingsTheirProfilesDoNotAdmit()
    {
        TheoryData<string, string> pairs = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach ((string profileId, string[] parts) in QualifiedEntries())
        {
            string unqualified = $"{parts[0]}^{parts[1]}";
            if (!IheProfileCatalogue.Find(profileId)!.MessageTypes!.Contains(unqualified, StringComparer.Ordinal)
                && seen.Add($"{profileId}|{unqualified}"))
            {
                pairs.Add(profileId, unqualified);
            }
        }

        return pairs;
    }

    /// <summary>
    /// Every (profile, qualified message type) pair the catalogue lists.
    /// </summary>
    public static TheoryData<string, string> QualifiedTransactions()
    {
        TheoryData<string, string> pairs = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach ((string profileId, string[] parts) in QualifiedEntries())
        {
            string qualified = string.Join('^', parts);
            if (seen.Add($"{profileId}|{qualified}"))
            {
                pairs.Add(profileId, qualified);
            }
        }

        return pairs;
    }

    #endregion

    #region Test Methods

    /// <summary>
    /// The load-bearing one: a profile that states its transactions rejects a message that is not one of them.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProfilesStatingTransactions))]
    public void AProfileStatingItsTransactionsRejectsAForeignMessageType(string profileId)
        => Assert.True(
            RejectsMessageType(profileId, ForeignMessageType),
            $"'{profileId}' states its transactions but does not pin MSH-9 to them, so a message of any type "
            + "passes under it. Hl7Validator derives the pin in MshPinsByProfile — check nothing filters this "
            + "profile out of it, and that the validator applies it.");

    /// <summary>
    /// And the converse: a profile rejects a transaction only some <em>other</em> catalogued profile defines.
    /// </summary>
    /// <remarks>
    /// This is what catches a pin reading the wrong profile's transactions — a special case keyed on the wrong
    /// id, or a derivation that picks up a neighbouring entry's values.
    /// <para>
    /// <b>Asserting the profile accepts its own transactions would not catch it</b>, and that was this test's
    /// first form. A message of the profile's own type <em>matches its imported profile</em>, whose constraints
    /// pin MSH-9 themselves and so suppress the hand pin entirely — the wrong pin never speaks, and the plant
    /// passed. Proved by planting exactly that (MEMLS's pin given MEMDMC's values) and watching sixteen tests
    /// stay green. The harm of a wrong pin is at the other end: MEMLS would accept <c>ORU^R44</c>, MEMDMC's
    /// transaction, because nothing then matches it and the wrong list admits it.
    /// </para>
    /// <para>
    /// So the sibling transactions are the only place a wrong pin is observable, which makes them the only
    /// honest thing to assert. The pairs are derived from the catalogue, so two profiles sharing a transaction
    /// (DEC and IDCO both define <c>ORU^R01^ORU_R01</c>) never generate a pair against each other.
    /// </para>
    /// </remarks>
    [Theory]
    [MemberData(nameof(ProfilesAgainstOtherProfilesTransactions))]
    public void AProfileRejectsATransactionOnlyAnotherProfileDefines(string profileId, string msgType)
        => Assert.True(
            RejectsMessageType(profileId, msgType),
            $"'{profileId}' does not define '{msgType}' but accepts it, so its MSH-9 pin is not reading its own "
            + "transactions — usually a special case keyed on the wrong profile id.");

    /// <summary>
    /// A profile listing only the qualified spelling of a type reports the unqualified spelling as an Error.
    /// </summary>
    /// <remarks>
    /// Where a profile requires MSH-9.3, the pin is the only rule that can say so as an Error. A two-component
    /// MSH-9 finds no profile requiring the component — only one permitting it, which this row by construction is
    /// not — so that profile's own component usage never runs, and base HL7's
    /// <c>Component-Required</c> is a Warning. Narrowing the pin to <c>CODE^EVENT</c> downgrades exactly these —
    /// ACM's two transactions and PIX's query among them, which nothing else pins.
    /// </remarks>
    [Theory]
    [MemberData(nameof(UnqualifiedSpellingsTheirProfilesDoNotAdmit))]
    public void AnUnqualifiedSpellingIsAnErrorWhereOnlyTheQualifiedFormIsListed(string profileId, string msgType)
        => Assert.True(
            ReportsAnErrorAtMsh9(profileId, msgType),
            $"'{profileId}' lists only the qualified form of '{msgType}', yet the unqualified spelling draws no "
            + "Error at MSH-9 — the requirement that MSH-9.3 be present has lost its only Error-level rule.");

    /// <summary>
    /// A qualified type naming the wrong structure is reported as an Error, whichever rule reports it.
    /// </summary>
    /// <remarks>
    /// Asserted on field and severity rather than on a rule id, because two rules can own this finding: the pin,
    /// and <c>MSH-MessageStructure</c> for a type whose structure is sourced. What must never happen is silence,
    /// and that is the case this exists for — for every catalogued type the structure map does not source, ACM's
    /// <c>ORA^R41</c> and PDQ's <c>RSP^K22</c> among them, the catalogue's entry is the only place the structure
    /// code exists at all, so a pin that stopped reading it would let any structure through.
    /// </remarks>
    [Theory]
    [MemberData(nameof(QualifiedTransactions))]
    public void AWrongStructureCodeIsAnError(string profileId, string msgType)
    {
        string[] parts = msgType.Split('^');

        Assert.True(
            ReportsAnErrorAtMsh9(profileId, $"{parts[0]}^{parts[1]}^ZZZ_Z99"),
            $"'{profileId}' lists '{msgType}', yet the same code and event naming structure ZZZ_Z99 draws no Error "
            + "at MSH-9.");
    }

    #endregion
}
