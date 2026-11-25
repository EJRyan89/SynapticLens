using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Generator.Tests;

/// <summary>
/// Each generation refusal carries the kind that names it, so a renderer can tell them apart without reading
/// the English sentence.
/// </summary>
/// <remarks>
/// <para>
/// The sibling suites already prove each of these paths refuses, and assert a phrase of the sentence to say
/// <em>which</em> refusal it is. That phrase is exactly what this feature exists to stop being the only
/// machine-readable thing about a failure — so the kinds are pinned here, per path, rather than by adding an
/// assertion to each of those tests and leaving the sentence as the identifier.
/// </para>
/// <para>
/// <c>FailureKindVocabularyTests</c> proves the vocabulary is complete and reaches the contract; it cannot see
/// which kind a given site throws, so a constant copied to the wrong path passes it. This is what catches that.
/// </para>
/// <para>
/// The expectations are <b>literals rather than the constants the throw sites use</b>: an expectation written as
/// <c>GenerationRefusalKinds.UnknownMessageType</c> would agree with the production code whatever that constant's
/// value became, which is the assert-a-constant-against-itself trap in <c>docs/guidelines/code-review.md</c>.
/// </para>
/// <para>
/// <b>Sixteen of the seventeen kinds are here.</b> <c>OptionalSegmentCombinationNotAdmitted</c> is the exception,
/// and not from oversight: it guards the case where each segment resolves alone but the combination does not,
/// and no imported profile has such a combination today — DEC's <c>ORU^R01</c> offers <c>NK1</c>, <c>PV1</c> and
/// <c>TQ1</c>, and every subset of them orders. The path stays because a profile import can make it reachable
/// without anyone touching the generator, which is exactly when an unguarded path is worst.
/// </para>
/// </remarks>
public class GenerationRefusalKindTests
{
    #region Non-Public Data Members

    private readonly Hl7MessageGenerator _generator = new();

    private static readonly Hl7Standard Dec =
        new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdDec)]);

    private static readonly Hl7Standard Pam =
        new(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.ItiPamEncounter)]);

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The kind of the refusal <paramref name="spec"/> raises.
    /// </summary>
    private string KindOf(GenerationSpec spec)
        => Assert.Throws<GenerationRefusedException>(() => _generator.Generate(spec)).Kind;

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void AnUnknownTypeIsNamedAsOne()
        => Assert.Equal(
            "UnknownMessageType",
            KindOf(new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = "XYZ^Z99" }));

    [Fact]
    public void ATypeTheTargetDoesNotAdmitIsNamedSeparately()
        => Assert.Equal(
            "MessageTypeNotAdmitted",
            KindOf(new GenerationSpec { MsgType = "ADT^A01", Standard = Dec }));

    [Fact]
    public void AMalformedLocalSegmentIdIsNamed()
        => Assert.Equal(
            "LocalSegmentIdMalformed",
            KindOf(new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = "ADT^A01", LocalSegments = ["Z-1"] }));

    [Fact]
    public void ALocalSegmentListedTwiceIsNamed()
        => Assert.Equal(
            "LocalSegmentListedTwice",
            KindOf(new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = "ADT^A01", LocalSegments = ["ZXT", "ZXT"] }));

    [Fact]
    public void ALocalIdTheProfileDefinesIsNamed()
        => Assert.Equal(
            "LocalSegmentDefinedByProfile",
            KindOf(new GenerationSpec { MsgType = "ADT^A01", Standard = Pam, LocalSegments = ["ZBE"] }));

    [Fact]
    public void ATargetPublishingNoStructureIsNamed()
        => Assert.Equal(
            "NoStructureForOptionalSegment",
            KindOf(new GenerationSpec
            {
                MsgType = "ADT^A01",
                Standard = new Hl7Standard(Hl7Version.V251, []),
                OptionalSegments = ["NK1"],
            }));

    [Fact]
    public void AnOptionalSegmentListedTwiceIsNamed()
        => Assert.Equal(
            "OptionalSegmentListedTwice",
            KindOf(new GenerationSpec { MsgType = "ORU^R01", Standard = Dec, OptionalSegments = ["NK1", "NK1"] }));

    [Fact]
    public void ASegmentAlreadyCarriedIsNamed()
        => Assert.Equal(
            "OptionalSegmentAlreadyCarried",
            KindOf(new GenerationSpec
            {
                MsgType = "ORU^R01",
                Standard = Dec,
                OptionalSegments = [Hl7Segments.Pid],
            }));

    [Fact]
    public void AnUnsupportedSegmentIsNamed()
        => Assert.Equal(
            "OptionalSegmentNotSupported",
            KindOf(new GenerationSpec
            {
                MsgType = "ORU^R01",
                Standard = Dec,
                OptionalSegments = [Hl7Segments.Sft],
            }));

    [Fact]
    public void ASegmentPlacedAtSeveralPositionsIsNamed()
        => Assert.Equal(
            "OptionalSegmentPlacedSeveralWays",
            KindOf(new GenerationSpec { MsgType = "ORU^R01", Standard = Dec, OptionalSegments = ["NTE"] }));

    [Fact]
    public void ASegmentThisBuildCannotFillIsNamed()
        => Assert.Equal(
            "OptionalSegmentNotFillable",
            KindOf(new GenerationSpec { MsgType = "ORU^R01", Standard = Dec, OptionalSegments = ["UAC"] }));

    [Fact]
    public void ASegmentTheProfilePlacesNowhereIsNamed()
        => Assert.Equal(
            "OptionalSegmentNotPlaced",
            KindOf(new GenerationSpec { MsgType = "ORU^R01", Standard = Dec, OptionalSegments = ["GT1"] }));

    [Fact]
    public void ASegmentGivenTwoInstanceCountsIsNamed()
        => Assert.Equal(
            "InstancesListedTwice",
            KindOf(new GenerationSpec
            {
                MsgType = "ORU^R01",
                Standard = Dec,
                Instances = [new SegmentInstances(Hl7Segments.Obx, 2), new SegmentInstances(Hl7Segments.Obx, 3)],
            }));

    [Fact]
    public void AnInstanceCountBelowOneIsNamed()
        => Assert.Equal(
            "InstanceCountInvalid",
            KindOf(new GenerationSpec
            {
                MsgType = "ORU^R01",
                Standard = Dec,
                Instances = [new SegmentInstances(Hl7Segments.Obx, 0)],
            }));

    [Fact]
    public void InstancesOfASegmentTheMessageDoesNotCarryAreNamed()
        => Assert.Equal(
            "InstancesOfUncarriedSegment",
            KindOf(new GenerationSpec { MsgType = "ADT^A01", Standard = Pam, Instances = [new SegmentInstances("NK1", 2)] }));

    [Fact]
    public void MoreInstancesThanThePositionAdmitsAreNamed()
        => Assert.Equal(
            "InstancesNotAdmitted",
            KindOf(new GenerationSpec
            {
                MsgType = "ADT^A01",
                Standard = Pam,
                Instances = [new SegmentInstances(Hl7Segments.Pid, 2)],
            }));

    #endregion
}
