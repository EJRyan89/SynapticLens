using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Generator.Tests;

/// <summary>
/// Locally defined segments a generated set carries after the ones its structure requires.
/// </summary>
/// <remarks>
/// Kept apart from <see cref="Hl7MessageGeneratorTests"/>, whose headline is that a generated message validates
/// with no findings at all. A local segment changes that on purpose — a profile's structure cannot say anything
/// about a segment it does not name, and the validator says so — so these pin what the guarantee becomes instead:
/// no Error, nothing but that one coverage finding, and the positional checks still run over everything else.
/// </remarks>
public class GenerationLocalSegmentTests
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

    #endregion

    #region Public Interface

    /// <summary>
    /// Every generatable type, so a type added to the structure map is covered without editing this file.
    /// </summary>
    public static TheoryData<string> GeneratableTypes()
        => new([.. Hl7MessageStructures.GeneratableTypes]);

    /// <summary>
    /// Each target applying an imported profile, with every type it offers to generate.
    /// </summary>
    /// <remarks>
    /// Read from <see cref="Hl7MessageStructures.GeneratableTypesFor"/> rather than listed, so a type a profile
    /// starts to offer is covered here the day it is offered. What those lists contain is pinned with literals in
    /// <c>GeneratableTypesForTargetTests</c>.
    /// </remarks>
    public static TheoryData<string[], Hl7Version, string> ProfiledTargets()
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

        TheoryData<string[], Hl7Version, string> data = [];
        foreach ((string[] profileIds, Hl7Version version) in targets)
        {
            Hl7Standard target = new(version, [.. profileIds.Select(id => new AppliedProfile(id))]);
            foreach (string msgType in Hl7MessageStructures.GeneratableTypesFor(target))
            {
                data.Add(profileIds, version, msgType);
            }
        }

        return data;
    }

    #endregion

    #region Test Methods

    /// <summary>
    /// Local segments follow the required ones, in the order they were listed.
    /// </summary>
    [Fact]
    public void LocalSegmentsFollowTheRequiredOnesInTheOrderListed()
    {
        ParsedMessage msg = Assert.Single(_generator.Generate(new GenerationSpec
        {
            Standard = Targets.ItiCommonV26,
            MsgType = "ADT^A01",
            LocalSegments = ["ZXT", "ZAA"],
        }).Messages);

        string[] withoutLocal = SegmentIds(Assert.Single(
            _generator.Generate(new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = "ADT^A01" }).Messages));
        Assert.Equal([.. withoutLocal, "ZXT", "ZAA"], SegmentIds(msg));
    }

    /// <summary>
    /// Under a target whose imported profiles cover the type, the only finding is the one saying the profile
    /// could not check the local segment.
    /// </summary>
    /// <remarks>
    /// The §8.2 guarantee with local segments, made executable, over every target here that carries a published
    /// structure — the targets where a local segment has anything to be reported against. The default target is
    /// deliberately not among them: the ITI common constraints publish no structure, so a theory over it would
    /// assert "nothing but X" of empty reports and pass whatever the generator did.
    /// </remarks>
    [Theory]
    [MemberData(nameof(ProfiledTargets))]
    public void UnderAProfiledTargetTheOnlyFindingIsTheLocalSegmentOne(
        string[] profileIds, Hl7Version version, string msgType)
    {
        Hl7Standard target = new(version, [.. profileIds.Select(id => new AppliedProfile(id))]);
        ParsedMessage msg = Assert.Single(_generator.Generate(new GenerationSpec
        {
            MsgType = msgType,
            Standard = target,
            LocalSegments = ["ZXT"],
        }).Messages);

        IReadOnlyList<ValidationResult> results = new Hl7Validator(target).Validate(msg);

        Assert.NotEmpty(results);
        Assert.DoesNotContain(
            results, r => r is not { RuleName: "Profile-LocalSegment", Severity: Severity.Warning, Segment: "ZXT" });
    }

    /// <summary>
    /// With no profile applied, nothing is reported at all.
    /// </summary>
    /// <remarks>
    /// HL7 reserves the Z prefix for local segments (v2.6 §2.5.2), so base HL7 has nothing to say about one:
    /// <c>Segment-Unknown</c> does not fire on it and there is no attribute table to measure it against.
    /// </remarks>
    [Theory]
    [MemberData(nameof(GeneratableTypes))]
    public void WithNoProfileAppliedALocalSegmentReportsNothing(string msgType)
    {
        Hl7Standard baseTarget = new(Hl7Version.V251, []);
        ParsedMessage msg = Assert.Single(_generator.Generate(new GenerationSpec
        {
            MsgType = msgType,
            Standard = baseTarget,
            LocalSegments = ["ZXT"],
            Fields = [new GeneratedField("ZXT.1", FieldValueMode.Uniform, ["local"])],
        }).Messages);

        // A silence is only evidence where the thing it is silent about is there.
        Assert.Equal("local", msg.Field("ZXT", 1));
        Assert.Empty(new Hl7Validator(baseTarget).Validate(msg));
    }

    /// <summary>
    /// A local segment does not switch off the positional profile checks for the rest of the message.
    /// </summary>
    /// <remarks>
    /// The join between the generator and the validator's local-tail rule. OBX-4 is required of an
    /// observation-group OBX under DEC, and only the positional pass can say so, because DEC maps OBX to three
    /// definitions. Blanking it must still be reported with a local segment present — without the rule, the
    /// generated Z-segment made the message unplaceable and this went quiet.
    /// </remarks>
    [Fact]
    public void ALocalSegmentLeavesThePositionalChecksRunning()
    {
        ParsedMessage msg = Assert.Single(_generator.Generate(new GenerationSpec
        {
            MsgType = "ORU^R01",
            Standard = Dec,
            LocalSegments = ["ZXT"],
            Fields = [new GeneratedField("OBX.4", FieldValueMode.Uniform, [string.Empty])],
        }).Messages);

        IReadOnlyList<ValidationResult> results = new Hl7Validator(Dec).Validate(msg);

        Assert.Single(results, r => r.RuleName == "Profile-LocalSegment" && r.Segment == "ZXT");
        Assert.Contains(results, r => r is { RuleName: "Profile-FieldRequired", Segment: "OBX", FieldIndex: 4 });
    }

    /// <summary>
    /// A local segment is valued through the same fields as any other, cycling included.
    /// </summary>
    [Fact]
    public void ALocalSegmentIsValuedThroughFields()
    {
        GenerationResult result = _generator.Generate(new GenerationSpec
        {
            Standard = Targets.ItiCommonV26,
            MsgType = "ORU^R01",
            Count = 3,
            LocalSegments = ["ZXT"],
            Fields =
            [
                new GeneratedField("ZXT.1", FieldValueMode.Uniform, ["site"]),
                new GeneratedField("ZXT.3", FieldValueMode.Cycle, ["A", "B"]),
            ],
        });

        Assert.Empty(result.Warnings);
        Assert.Equal(["site", "site", "site"], result.Messages.Select(m => m.Field("ZXT", 1)));
        Assert.Equal(["A", "B", "A"], result.Messages.Select(m => m.Field("ZXT", 3)));
    }

    /// <summary>
    /// An id that is not a locally defined segment id is refused rather than generated.
    /// </summary>
    /// <remarks>
    /// A segment id is three characters (v2.6 §2.5.2) and a local one begins with Z. A standard id is refused
    /// because placing one correctly needs the ordering the structure map does not hold, and a lower-case id
    /// because the parser and every rule match ids exactly.
    /// </remarks>
    [Theory]
    [InlineData("OBX")]
    [InlineData("ABC")]
    [InlineData("zxt")]
    [InlineData("ZX")]
    [InlineData("ZXTT")]
    [InlineData("Z-1")]
    [InlineData("")]
    public void AnIdThatIsNotALocalSegmentIdIsRefused(string id)
    {
        GenerationRefusedException ex = Assert.Throws<GenerationRefusedException>(() => _generator.Generate(new GenerationSpec
        {
            Standard = Targets.ItiCommonV26,
            MsgType = "ADT^A01",
            LocalSegments = [id],
        }));

        Assert.Contains($"'{id}'", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The same local segment listed twice is refused.
    /// </summary>
    /// <remarks>
    /// A field path names a segment but not which occurrence, so the second copy could never be valued — it
    /// would be generated empty however the fields were set, and nothing would say why.
    /// </remarks>
    [Fact]
    public void ALocalSegmentListedTwiceIsRefused()
        => Assert.Throws<GenerationRefusedException>(() => _generator.Generate(new GenerationSpec
        {
            Standard = Targets.ItiCommonV26,
            MsgType = "ADT^A01",
            LocalSegments = ["ZXT", "ZXT"],
        }));

    /// <summary>
    /// A Z id the target's own profile defines is not local to that target, and is refused.
    /// </summary>
    /// <remarks>
    /// IHE PAM [ITI-31] defines <c>ZBE</c> and places it after the visit. HL7 reserving the prefix does not make
    /// it unused: under PAM the segment has a position and required fields, so appending a bare one would emit a
    /// message the target's own profile judges.
    /// </remarks>
    [Fact]
    public void AZSegmentTheTargetsProfileDefinesIsRefused()
    {
        Hl7Standard pam = new(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.ItiPamEncounter)]);

        GenerationRefusedException ex = Assert.Throws<GenerationRefusedException>(() => _generator.Generate(new GenerationSpec
        {
            MsgType = "ADT^A01",
            Standard = pam,
            LocalSegments = ["ZBE"],
        }));

        Assert.Contains("ZBE", ex.Message, StringComparison.Ordinal);
        Assert.Contains(IheProfileCatalogue.ItiPamEncounter, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The same id is local where no applied profile defines it.
    /// </summary>
    [Fact]
    public void AZSegmentIsLocalToATargetWhoseProfilesDoNotDefineIt()
    {
        Hl7Standard baseTarget = new(Hl7Version.V251, []);

        ParsedMessage msg = Assert.Single(_generator.Generate(new GenerationSpec
        {
            MsgType = "ADT^A01",
            Standard = baseTarget,
            LocalSegments = ["ZBE"],
        }).Messages);

        Assert.Equal("ZBE", SegmentIds(msg)[^1]);
    }

    #endregion
}
