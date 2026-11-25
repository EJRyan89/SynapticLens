using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// The positions a profile's structure leaves to the message: which segments a caller may add, and where each
/// one goes.
/// </summary>
/// <remarks>
/// The read counterpart of <see cref="IheMessageProfile.TryPlaceSegments"/>, and the knowledge the generator
/// needs to emit a standard optional segment rather than only a local one. A local segment conventionally goes
/// last, which is a position needing no ordering at all; a standard one has a published position, and only the
/// tree carries it.
/// <para>
/// Unit tests rather than conformance ones: no external document mandates that <em>we</em> read a structure this
/// way. The externally-sourced claims about these same structures — the publisher's own reference messages
/// placing — are in the conformance suite.
/// </para>
/// </remarks>
public class ProfileOptionalPlacementTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The one profile <paramref name="profileId"/> publishes for <paramref name="messageType"/>.
    /// </summary>
    private static IheMessageProfile Profile(string profileId, string messageType)
        => Assert.Single(IheMessageProfiles.FindAll(profileId, messageType));

    /// <summary>
    /// IHE PCD DEC's [PCD-01], the observation result this build is most exercised against.
    /// </summary>
    private static IheMessageProfile Dec()
        => Profile(IheProfileCatalogue.PcdDec, "ORU^R01^ORU_R01");

    /// <summary>
    /// A segment placement, named for itself.
    /// </summary>
    private static IheStructureNode Place(string segment, string usage)
        => new(segment, segment, usage, usage == "R", 1, null);

    /// <summary>
    /// A profile with nothing in it but <paramref name="structure"/> and the placements it offers.
    /// </summary>
    /// <remarks>
    /// Hand-built rather than embedded, because the shape under test is one no published profile here has — see
    /// the test using it. Every other member is empty: this exists to exercise the structure walk, and filling in
    /// field usage or bindings would only invite a reader to think they mattered to it.
    /// </remarks>
    private static IheMessageProfile SyntheticProfile(
        IReadOnlyList<IheStructureNode> structure,
        IReadOnlyDictionary<string, IheOptionalPlacement> optional)
        => new(
            "synthetic", "ADT^A01^ADT_A01", "test",
            new HashSet<string>(StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal),
            new Dictionary<string, IReadOnlyList<IheFieldUsage>>(),
            new Dictionary<string, IReadOnlyList<IheValueSetBinding>>(),
            structure,
            new Dictionary<string, IReadOnlyList<IheFieldUsage>>(),
            new Dictionary<string, IReadOnlyList<IheValueSetBinding>>(),
            new Dictionary<string, IheDatatype>(),
            new Dictionary<string, IReadOnlyList<IheConstraint>>(),
            new Dictionary<string, IReadOnlyList<IheConstraint>>(),
            new Dictionary<string, IReadOnlyList<IhePredicate>>(),
            new Dictionary<string, IReadOnlyList<IhePredicate>>(),
            new Dictionary<string, IReadOnlyList<IheConstraint>>(),
            new Dictionary<string, IReadOnlyList<IhePredicate>>(),
            new Dictionary<string, IReadOnlyList<IheValueSetBinding>>(),
            new HashSet<string>(StringComparer.Ordinal),
            optional);

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// A segment the structure places once, at a position it does not require, is an optional placement.
    /// </summary>
    /// <remarks>
    /// Expectations are literals read from [PCD-01]'s own published structure rather than from the derivation
    /// under test. <c>PV1</c> is the case worth stating: it is marked <c>R</c>, and it is optional all the same
    /// because the <c>VISIT</c> group holding it is not required — which is why the predicate is "required under
    /// a chain of required groups" rather than "usage is R".
    /// </remarks>
    [Fact]
    public void ASegmentPlacedOnceWhereTheStructureDoesNotRequireItIsAnOptionalPlacement()
    {
        IheMessageProfile dec = Dec();

        Assert.Equal(
            ["NK1", "PID", "PV1", "TQ1", "UAC"],
            dec.OptionalPlacements.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("PID_PCD", dec.OptionalPlacements["PID"].SegmentRef);
        Assert.Equal("R", dec.OptionalPlacements["PV1"].Usage);
        Assert.Equal("O", dec.OptionalPlacements["NK1"].Usage);
    }

    /// <summary>
    /// A segment the structure requires outright is not an optional placement.
    /// </summary>
    [Fact]
    public void ASegmentTheStructureRequiresIsNotAnOptionalPlacement()
    {
        IheMessageProfile dec = Dec();

        Assert.DoesNotContain("MSH", dec.OptionalPlacements.Keys);
        Assert.DoesNotContain("OBR", dec.OptionalPlacements.Keys);
        Assert.Contains("OBR", dec.RequiredSegments);
    }

    /// <summary>
    /// A segment the structure requires at <em>one</em> of its placements is required, however many optional
    /// placements it has besides.
    /// </summary>
    /// <remarks>
    /// PIV's <c>RGV^O15</c> places RXR three times, each marked R within its own group, but only one of those
    /// groups is itself required: <c>ORDER/GIVE</c>. The other two sit in <c>ORDER_DETAIL_SUPPLEMENT</c> and
    /// <c>ENCODING</c>, both optional. So a conformant message must carry RXR — through <c>GIVE</c> — and
    /// reading the requirement as "required at every placement" would drop it from the set.
    /// </remarks>
    [Fact]
    public void ASegmentRequiredAtOneOfSeveralPlacementsIsRequired()
        => Assert.Contains("RXR", Profile(IheProfileCatalogue.PcdPiv, "RGV^O15^RGV_O15").RequiredSegments);

    /// <summary>
    /// A name the structure places at several positions is not an optional placement, because no caller naming
    /// it could say which position it meant.
    /// </summary>
    /// <remarks>
    /// [PCD-01] places <c>OBX</c> three times — optional in the patient group, required in the observation group,
    /// unsupported in the specimen group — and <c>NTE</c> twice. This is the same ambiguity that makes a field
    /// path unable to address a repeated segment, and it is answered the same way: the position is not offered
    /// rather than guessed at.
    /// </remarks>
    [Fact]
    public void ANamePlacedAtSeveralPositionsIsNotAnOptionalPlacement()
    {
        IheMessageProfile dec = Dec();

        Assert.DoesNotContain("OBX", dec.OptionalPlacements.Keys);
        Assert.DoesNotContain("NTE", dec.OptionalPlacements.Keys);
        Assert.Contains("OBX", dec.StructureSegments);
        Assert.Contains("NTE", dec.StructureSegments);
    }

    /// <summary>
    /// A position the profile marks unsupported is not an optional placement.
    /// </summary>
    [Fact]
    public void AnUnsupportedPositionIsNotAnOptionalPlacement()
    {
        IheMessageProfile dec = Dec();

        Assert.DoesNotContain("SFT", dec.OptionalPlacements.Keys);
        Assert.DoesNotContain("PD1", dec.OptionalPlacements.Keys);
        Assert.Contains("SFT", dec.NotSupportedSegments);
    }

    /// <summary>
    /// The reading is faithful to the published structure rather than to what a message must carry: IHE PAM
    /// states <c>MSH</c> as required-but-may-be-empty, so it is an optional placement there.
    /// </summary>
    /// <remarks>
    /// Pinned deliberately, because the temptation is to special-case it. HL7 v2.6 §2.5.1 makes <c>MSH</c>
    /// mandatory whatever a profile's export says, but that is a fact about HL7 and not about this structure —
    /// so it belongs to the caller deciding what to offer, which already excludes every segment the message
    /// carries anyway. Reading it out here would make this member disagree with the document it reports.
    /// </remarks>
    [Fact]
    public void TheReadingIsFaithfulToTheStructureRatherThanToWhatAMessageMustCarry()
        => Assert.Contains(
            "MSH",
            Profile(IheProfileCatalogue.ItiPamIdentity, "ADT^A24^ADT_A24").OptionalPlacements.Keys);

    /// <summary>
    /// Ordering interleaves the requested optional segments with the required ones, as the structure places them.
    /// </summary>
    /// <remarks>
    /// The expectation is [PCD-01]'s own order: the patient group's <c>PID</c>, <c>NK1</c> and the visit it
    /// contains, then the order observation's <c>OBR</c>, its timing group, and the observation itself.
    /// </remarks>
    [Fact]
    public void OrderingInterleavesTheOptionalSegmentsWithTheRequiredOnes()
    {
        Assert.True(Dec().TryOrderSegments(
            [Hl7Segments.Pid, Hl7Segments.Obr, Hl7Segments.Obx],
            ["NK1", Hl7Segments.Pv1, "TQ1"],
            out IReadOnlyList<string> ordered));

        Assert.Equal(
            [Hl7Segments.Pid, "NK1", Hl7Segments.Pv1, Hl7Segments.Obr, "TQ1", Hl7Segments.Obx],
            ordered);
    }

    /// <summary>
    /// The structure decides the order, not the sequence the caller listed.
    /// </summary>
    /// <remarks>
    /// The one behavioural difference from a list of local segments, which is emitted in the order given because
    /// no structure places it. Asserted rather than left to the reader: a caller who reorders the list and sees
    /// no change should find that documented as intent.
    /// </remarks>
    [Fact]
    public void TheStructureDecidesTheOrderRatherThanTheSequenceTheCallerListed()
    {
        IheMessageProfile dec = Dec();
        string[] required = [Hl7Segments.Pid, Hl7Segments.Obr, Hl7Segments.Obx];

        Assert.True(dec.TryOrderSegments(required, ["TQ1", Hl7Segments.Pv1, "NK1"], out IReadOnlyList<string> one));
        Assert.True(dec.TryOrderSegments(required, ["NK1", "TQ1", Hl7Segments.Pv1], out IReadOnlyList<string> two));

        Assert.Equal(one, two);
    }

    /// <summary>
    /// A required segment named twice is placed twice, at the one position that admits it.
    /// </summary>
    /// <remarks>
    /// IHE PAM [ITI-30]'s <c>ADT^A24</c> links two patients: its <c>PATIENT</c> group carries one <c>PID</c> node
    /// and repeats twice, so a structure walk that emitted each node once would strand the second. The same
    /// greedy run <c>TryPlaceSegments</c> makes when reading such a message.
    /// </remarks>
    [Fact]
    public void ARequiredSegmentNamedTwiceIsPlacedTwice()
    {
        Assert.True(Profile(IheProfileCatalogue.ItiPamIdentity, "ADT^A24^ADT_A24").TryOrderSegments(
            [Hl7Segments.Evn, Hl7Segments.Pid, Hl7Segments.Pid],
            [],
            out IReadOnlyList<string> ordered));

        Assert.Equal([Hl7Segments.Evn, Hl7Segments.Pid, Hl7Segments.Pid], ordered);
    }

    /// <summary>
    /// A required segment the structure does not place refuses the whole ordering.
    /// </summary>
    /// <remarks>
    /// All or nothing, for the reason <see cref="IheMessageProfile.TryPlaceSegments"/> is: a caller told the
    /// structure and the required-segment map disagree can say so, where one handed a partial order would emit a
    /// message whose shape neither source sanctions. [PCD-01] places no <c>EVN</c> anywhere.
    /// </remarks>
    [Fact]
    public void ARequiredSegmentTheStructureDoesNotPlaceRefusesTheWholeOrdering()
    {
        Assert.False(Dec().TryOrderSegments(
            [Hl7Segments.Pid, Hl7Segments.Evn],
            [],
            out IReadOnlyList<string> ordered));

        Assert.Empty(ordered);
    }

    /// <summary>
    /// Ordering fills the position the profile supports, never one it marks unsupported.
    /// </summary>
    /// <remarks>
    /// <strong>The shape is synthetic because no embedded profile has it</strong>, and that is the reason to
    /// write the test rather than a reason not to: a name placed once where the structure supports it and once
    /// where it does not is a perfectly legal profile, and the walk has to reach past the unsupported position to
    /// the usable one. With the structure below, filling the wrong one yields <c>PID NTE OBX</c> instead of
    /// <c>PID OBX NTE</c> — a message the matcher rejects, and one this build would then have generated itself.
    /// <para>
    /// Mutation testing is what found this uncovered: the skip survived every mutant because the embedded
    /// profiles cannot reach it. An unreachable guard is exactly the kind that rots unnoticed, so it gets a
    /// message of its own rather than a comment saying it is defensive.
    /// </para>
    /// </remarks>
    [Fact]
    public void OrderingFillsTheSupportedPositionRatherThanAnUnsupportedOne()
    {
        IheMessageProfile profile = SyntheticProfile(
            [
                Place(Hl7Segments.Pid, "R"),
                Place("NTE", "X"), // the publisher's own usage code, as a literal rather than the constant under test
                Place(Hl7Segments.Obx, "R"),
                Place("NTE", "O"),
            ],
            new Dictionary<string, IheOptionalPlacement>(StringComparer.Ordinal)
            {
                ["NTE"] = new IheOptionalPlacement("NTE", "O"),
            });

        Assert.True(profile.TryOrderSegments(
            [Hl7Segments.Pid, Hl7Segments.Obx],
            ["NTE"],
            out IReadOnlyList<string> ordered));

        Assert.Equal([Hl7Segments.Pid, Hl7Segments.Obx, "NTE"], ordered);
    }

    /// <summary>
    /// An optional segment with no placement refuses the ordering rather than being silently dropped.
    /// </summary>
    [Fact]
    public void AnOptionalSegmentWithNoPlacementRefusesTheOrdering()
    {
        Assert.False(Dec().TryOrderSegments(
            [Hl7Segments.Pid, Hl7Segments.Obr, Hl7Segments.Obx],
            [Hl7Segments.Obx],
            out IReadOnlyList<string> ordered));

        Assert.Empty(ordered);
    }

    /// <summary>
    /// A message ordered from the required segments plus every optional placement is one the matcher then places.
    /// </summary>
    /// <remarks>
    /// The join between the two directions, and the guarantee a generator rests on: a message built from
    /// <see cref="IheMessageProfile.TryOrderSegments(IReadOnlyList{string}, IEnumerable{string}, out IReadOnlyList{string})"/> resolves against
    /// <see cref="IheMessageProfile.TryPlaceSegments"/>, so it never draws
    /// <see cref="ValidationRules.ProfileSegmentOrder"/>. Ranged over <see cref="IheMessageProfiles.All"/> rather
    /// than a list someone remembered to extend, taking the widest shape a caller can ask for.
    /// <para>
    /// <strong>The required segments have to be in it.</strong> An ordering of optional placements alone is not
    /// a message and is not expected to place: [PCD-01]'s <c>TQ1</c> sits inside the order observation, which the
    /// matcher enters only on the <c>OBR</c> that opens it, so omitting <c>OBR</c> correctly strands it. The
    /// required set comes from <see cref="Hl7MessageStructures"/>, which is what a generator would emit, and
    /// types absent from that map are skipped because there is no message to build.
    /// </para>
    /// <para>
    /// Not circular despite both sides reading one resource: the two walks are written independently — this one
    /// emits positions in document order, <c>Consume</c> descends groups resolving instances — and it is a
    /// shared <em>traversal</em> that would hide a misreading, not a shared document.
    /// </para>
    /// </remarks>
    [Fact]
    public void AMessageOrderedFromTheRequiredAndOptionalSegmentsIsOneTheMatcherPlaces()
    {
        int built = 0;

        Assert.All(IheMessageProfiles.All, profile =>
        {
            if (Hl7MessageStructures.RequiredSegments(profile.MessageType) is not IReadOnlyList<string> required)
            {
                return;
            }

            // What a generator asks for: the positions left to the message, less anything it already carries.
            string[] optional =
            [
                .. profile.OptionalPlacements.Keys
                    .Where(s => !required.Contains(s, StringComparer.Ordinal) && s != Hl7Segments.Msh),
            ];

            Assert.True(
                profile.TryOrderSegments(required, optional, out IReadOnlyList<string> ordered),
                $"{profile.ProfileId} {profile.MessageType} could not order {string.Join(' ', required)} "
                + $"with {string.Join(' ', optional)}");

            built++;
            Assert.True(
                profile.TryPlaceSegments([Hl7Segments.Msh, .. ordered], out _, out int stoppedAt),
                $"{profile.ProfileId} {profile.MessageType} ordered {string.Join(' ', ordered)}, "
                + $"which stopped placing at index {stoppedAt}");
        });

        // Non-vacuity: a member that returned nothing would satisfy every assertion above perfectly.
        Assert.True(built >= 20, $"only {built} profiles contributed a message");
    }

    #endregion
}
