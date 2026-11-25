using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Generator.Tests;

/// <summary>
/// Standard optional segments a generated set carries, each at the position its profile publishes for it.
/// </summary>
/// <remarks>
/// The other half of <see cref="GenerationLocalSegmentTests"/>, and a stronger guarantee than it. A local segment
/// no structure names costs the verdict one <c>Profile-LocalSegment</c> Warning; a standard optional segment is
/// one the structure <em>does</em> place, so §8.2's first guarantee survives intact — the message still validates
/// with no findings at all. That is what makes the derivation below safe to state as a rule rather than a list:
/// an offer this build cannot honour turns the headline theory red.
/// </remarks>
public class GenerationOptionalSegmentTests
{
    #region Non-Public Data Members

    private readonly Hl7MessageGenerator _generator = new();

    private static readonly Hl7Standard Dec =
        new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdDec)]);

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The ids of <paramref name="msg"/>'s segments, in document order.
    /// </summary>
    private static string[] SegmentIds(ParsedMessage msg)
        => [.. msg.OrderedSegments.Select(s => s.Id)];

    /// <summary>
    /// The targets whose profiles publish a structure, each with every type it offers to generate.
    /// </summary>
    private static IEnumerable<(Hl7Standard Target, string MsgType)> ProfiledTypes()
    {
        (string[] ProfileIds, Hl7Version Version)[] targets =
        [
            ([IheProfileCatalogue.PcdDec], Hl7Version.V26),
            ([IheProfileCatalogue.PcdAcm], Hl7Version.V26),
            ([IheProfileCatalogue.PcdIpec], Hl7Version.V26),
            ([IheProfileCatalogue.PcdIdco], Hl7Version.V26),
            ([IheProfileCatalogue.PcdPiv], Hl7Version.V26),
            ([IheProfileCatalogue.ItiPamEncounter], Hl7Version.V251),
            ([IheProfileCatalogue.ItiPamIdentity], Hl7Version.V251),
            (["iti-pix", IheProfileCatalogue.ItiPamIdentity], Hl7Version.V251),
        ];

        foreach ((string[] profileIds, Hl7Version version) in targets)
        {
            Hl7Standard target = new(version, [.. profileIds.Select(id => new AppliedProfile(id))]);
            foreach (string msgType in Hl7MessageStructures.GeneratableTypesFor(target))
            {
                yield return (target, msgType);
            }
        }
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// Every optional segment every profiled target offers, one case each.
    /// </summary>
    /// <remarks>
    /// Read from <see cref="Hl7MessageGenerator.OptionalSegmentsFor"/> rather than listed, so a segment this
    /// build starts offering is covered the day it is offered — and the day it starts offering one it cannot
    /// honour, this is what says so. What the lists themselves contain is pinned with literals below.
    /// </remarks>
    public static TheoryData<Hl7Standard, string, string> OfferedOptionalSegments()
    {
        TheoryData<Hl7Standard, string, string> data = [];
        foreach ((Hl7Standard target, string msgType) in ProfiledTypes())
        {
            foreach (string segment in Hl7MessageGenerator.OptionalSegmentsFor(target, msgType))
            {
                data.Add(target, msgType, segment);
            }
        }

        return data;
    }

    /// <summary>
    /// Every profiled target and type, whether or not it offers anything.
    /// </summary>
    public static TheoryData<Hl7Standard, string> ProfiledTargets()
    {
        TheoryData<Hl7Standard, string> data = [];
        foreach ((Hl7Standard target, string msgType) in ProfiledTypes())
        {
            data.Add(target, msgType);
        }

        return data;
    }

    #endregion

    #region Test Methods

    /// <summary>
    /// A message carrying an offered optional segment validates with no findings at all.
    /// </summary>
    /// <remarks>
    /// The headline, and the guard that lets the offer be derived rather than hand-listed. Placement is only half
    /// of it: the segment also has to be <em>filled</em> well enough to satisfy what the profile requires at that
    /// position, including any value set bound to a field and any constraint stated on the definition. Those are
    /// not things the derivation reasons about — this is what reasons about them, by asking the validator.
    /// </remarks>
    [Theory]
    [MemberData(nameof(OfferedOptionalSegments))]
    public void AMessageCarryingAnOfferedOptionalSegmentValidatesWithNoFindings(
        Hl7Standard target, string msgType, string segment)
    {
        ParsedMessage msg = Assert.Single(_generator.Generate(new GenerationSpec
        {
            MsgType = msgType,
            Standard = target,
            OptionalSegments = [segment],
        }).Messages);

        Assert.Contains(segment, SegmentIds(msg));
        Assert.Empty(new Hl7Validator(target).Validate(msg));
    }

    /// <summary>
    /// Every optional segment a target offers can be taken at once, still with no findings.
    /// </summary>
    /// <remarks>
    /// Separate from the case above because the failure is different: one segment at a time proves each position
    /// individually, and says nothing about whether two of them can coexist — which is where an ordering defect
    /// would actually show.
    /// </remarks>
    [Theory]
    [MemberData(nameof(ProfiledTargets))]
    public void EveryOptionalSegmentATargetOffersCanBeTakenAtOnce(Hl7Standard target, string msgType)
    {
        IReadOnlyCollection<string> offered = Hl7MessageGenerator.OptionalSegmentsFor(target, msgType);
        ParsedMessage msg = Assert.Single(_generator.Generate(new GenerationSpec
        {
            MsgType = msgType,
            Standard = target,
            OptionalSegments = [.. offered],
        }).Messages);

        Assert.All(offered, segment => Assert.Contains(segment, SegmentIds(msg)));
        Assert.Empty(new Hl7Validator(target).Validate(msg));
    }

    /// <summary>
    /// What IHE PCD DEC offers for its [PCD-01], as literals.
    /// </summary>
    /// <remarks>
    /// Read from the published structure rather than from the derivation under test. <c>NK1</c> needs only its set
    /// id; <c>PV1</c> has a template already, and is optional because the <c>VISIT</c> group holding it is;
    /// <c>TQ1</c> requires no field at all. <c>UAC</c> is the one [PCD-01] places that is deliberately absent —
    /// its UAC-1.1 is bound to HL70615 and UAC-2 is an ED, neither of which this build can fill.
    /// </remarks>
    [Fact]
    public void DecOffersThePositionsItPublishesAndThisBuildCanFill()
    {
        Assert.Equal(["NK1", Hl7Segments.Pv1, "TQ1"], Hl7MessageGenerator.OptionalSegmentsFor(Dec, "ORU^R01"));
        Assert.Contains("UAC", Assert.Single(
            IheMessageProfiles.FindAll(IheProfileCatalogue.PcdDec, "ORU^R01^ORU_R01")).OptionalPlacements.Keys);
    }

    /// <summary>
    /// The theories above range over a corpus worth ranging over.
    /// </summary>
    /// <remarks>
    /// Their data is the offer itself, so an offer that narrowed to nothing would leave them passing over almost
    /// no cases — and only DEC's literals above would notice, for one target out of eight. A count is the cheapest
    /// thing that fails when the derivation quietly stops finding positions.
    /// <para>
    /// The floors sit well below what the derivation finds. Deliberately loose, because what they pin is that the
    /// derivation still finds positions at all, not how many — a profile added or a template improved moves the
    /// count of positions and should not move this test.
    /// </para>
    /// </remarks>
    [Fact]
    public void EveryProfiledTargetContributesPositionsToTheTheories()
    {
        (Hl7Standard Target, string MsgType)[] types = [.. ProfiledTypes()];
        int offered = types.Sum(t => Hl7MessageGenerator.OptionalSegmentsFor(t.Target, t.MsgType).Count);

        Assert.True(types.Length >= 15, $"only {types.Length} profiled target/type pairs");
        Assert.True(offered >= 60, $"only {offered} positions offered across them");
    }

    /// <summary>
    /// The optional segments land where the structure places them, not where they were listed.
    /// </summary>
    /// <remarks>
    /// [PCD-01]'s own order: the patient group's <c>PID</c> and <c>NK1</c> and the visit it contains, then the
    /// order observation's <c>OBR</c>, its timing group, and the observation. Listed here back to front, so the
    /// assertion fails if the list is what decides — the behavioural difference from
    /// <see cref="GenerationSpec.LocalSegments"/>, which is emitted in the order given.
    /// </remarks>
    [Fact]
    public void OptionalSegmentsLandWhereTheStructurePlacesThemRatherThanWhereTheyWereListed()
    {
        ParsedMessage msg = Assert.Single(_generator.Generate(new GenerationSpec
        {
            MsgType = "ORU^R01",
            Standard = Dec,
            OptionalSegments = ["TQ1", Hl7Segments.Pv1, "NK1"],
        }).Messages);

        Assert.Equal(
            [Hl7Segments.Msh, Hl7Segments.Pid, "NK1", Hl7Segments.Pv1, Hl7Segments.Obr, "TQ1", Hl7Segments.Obx],
            SegmentIds(msg));
    }

    /// <summary>
    /// With no optional segments asked for, the message is exactly what it was before.
    /// </summary>
    /// <remarks>
    /// The regression this feature could most easily cause: the ordering walk is only reached when something is
    /// asked for, so every existing generated set keeps the shape the structure map gives it.
    /// </remarks>
    [Fact]
    public void AnEmptyOptionalListLeavesTheMessageExactlyAsItWas()
        => Assert.Equal(
            SegmentIds(Assert.Single(
                _generator.Generate(new GenerationSpec { MsgType = "ORU^R01", Standard = Dec }).Messages)),
            SegmentIds(Assert.Single(_generator.Generate(new GenerationSpec
            {
                MsgType = "ORU^R01",
                Standard = Dec,
                OptionalSegments = [],
            }).Messages)));

    /// <summary>
    /// An optional segment is valued through the same fields as any other, cycling included.
    /// </summary>
    [Fact]
    public void AnOptionalSegmentIsValuedThroughFields()
    {
        GenerationResult result = _generator.Generate(new GenerationSpec
        {
            MsgType = "ORU^R01",
            Standard = Dec,
            Count = 3,
            OptionalSegments = ["NK1"],
            Fields =
            [
                new GeneratedField("NK1.2", FieldValueMode.Uniform, ["Doe^John"]),
                new GeneratedField("NK1.3", FieldValueMode.Cycle, ["SPO", "CHD"]),
            ],
        });

        Assert.Empty(result.Warnings);
        Assert.Equal(["Doe^John", "Doe^John", "Doe^John"], result.Messages.Select(m => m.Field("NK1", 2)));
        Assert.Equal(["SPO", "CHD", "SPO"], result.Messages.Select(m => m.Field("NK1", 3)));
    }

    /// <summary>
    /// A segment the structure places at several positions is refused, naming the ambiguity.
    /// </summary>
    /// <remarks>
    /// [PCD-01] places <c>NTE</c> twice, so a caller naming it has not said which one — the same answer a local
    /// segment listed twice gets, for the same reason: no field path could then address it either.
    /// </remarks>
    [Fact]
    public void ASegmentPlacedAtSeveralPositionsIsRefused()
        => Assert.Contains(
            "several positions",
            Assert.Throws<GenerationRefusedException>(() => _generator.Generate(new GenerationSpec
            {
                MsgType = "ORU^R01",
                Standard = Dec,
                OptionalSegments = ["NTE"],
            })).Message);

    /// <summary>
    /// A segment the message already carries is refused rather than emitted twice.
    /// </summary>
    [Fact]
    public void ASegmentTheMessageAlreadyCarriesIsRefused()
        => Assert.Contains(
            "already carries",
            Assert.Throws<GenerationRefusedException>(() => _generator.Generate(new GenerationSpec
            {
                MsgType = "ORU^R01",
                Standard = Dec,
                OptionalSegments = [Hl7Segments.Pid],
            })).Message);

    /// <summary>
    /// A segment the profile marks unsupported is refused.
    /// </summary>
    [Fact]
    public void AnUnsupportedSegmentIsRefused()
        => Assert.Contains(
            "not supported",
            Assert.Throws<GenerationRefusedException>(() => _generator.Generate(new GenerationSpec
            {
                MsgType = "ORU^R01",
                Standard = Dec,
                OptionalSegments = [Hl7Segments.Sft],
            })).Message);

    /// <summary>
    /// A segment whose required fields this build cannot fill is refused rather than emitted incomplete.
    /// </summary>
    /// <remarks>
    /// <c>UAC</c> is a published position, so this is not "unknown" — it is a position the generator declines,
    /// and saying which is what lets a caller tell the two apart.
    /// </remarks>
    [Fact]
    public void ASegmentThisBuildCannotFillIsRefused()
        => Assert.Contains(
            "cannot fill",
            Assert.Throws<GenerationRefusedException>(() => _generator.Generate(new GenerationSpec
            {
                MsgType = "ORU^R01",
                Standard = Dec,
                OptionalSegments = ["UAC"],
            })).Message);

    /// <summary>
    /// A segment listed twice is refused, as a local one is.
    /// </summary>
    [Fact]
    public void ASegmentListedTwiceIsRefused()
        => Assert.Contains(
            "listed twice",
            Assert.Throws<GenerationRefusedException>(() => _generator.Generate(new GenerationSpec
            {
                MsgType = "ORU^R01",
                Standard = Dec,
                OptionalSegments = ["NK1", "NK1"],
            })).Message);

    /// <summary>
    /// With no profile publishing a structure for the type, there is no position to place one at, and the whole
    /// list is refused.
    /// </summary>
    /// <remarks>
    /// The base standard import carries which structure a type is sent as, not the order of the segments within
    /// it, so nothing here could say where a segment belongs. Refusing is the same answer a type with no known
    /// structure already gets, rather than appending and calling it a position.
    /// </remarks>
    [Fact]
    public void WithNoPublishedStructureTheWholeListIsRefused()
    {
        Hl7Standard baseTarget = new(Hl7Version.V251, []);

        Assert.Empty(Hl7MessageGenerator.OptionalSegmentsFor(baseTarget, "ADT^A01"));
        Assert.Contains(
            "publishes no structure",
            Assert.Throws<GenerationRefusedException>(() => _generator.Generate(new GenerationSpec
            {
                MsgType = "ADT^A01",
                Standard = baseTarget,
                OptionalSegments = ["NK1"],
            })).Message);
    }

    /// <summary>
    /// Optional and local segments compose: the standard ones sit where the structure places them and the local
    /// ones still follow everything.
    /// </summary>
    /// <remarks>
    /// The join between this and <see cref="GenerationSpec.LocalSegments"/>. A local segment's trailing run is
    /// what the validator sets aside before matching, so it has to stay trailing however the rest is ordered —
    /// and the one finding is still the local segment's own.
    /// </remarks>
    [Fact]
    public void OptionalAndLocalSegmentsCompose()
    {
        ParsedMessage msg = Assert.Single(_generator.Generate(new GenerationSpec
        {
            MsgType = "ORU^R01",
            Standard = Dec,
            OptionalSegments = ["NK1"],
            LocalSegments = ["ZXT"],
        }).Messages);

        Assert.Equal(
            [Hl7Segments.Msh, Hl7Segments.Pid, "NK1", Hl7Segments.Obr, Hl7Segments.Obx, "ZXT"],
            SegmentIds(msg));
        Assert.Single(
            new Hl7Validator(Dec).Validate(msg),
            r => r is { RuleName: "Profile-LocalSegment", Severity: Severity.Warning, Segment: "ZXT" });
    }

    #endregion
}
