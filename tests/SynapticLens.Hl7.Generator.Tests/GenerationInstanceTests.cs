using System.Globalization;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Generator.Tests;

/// <summary>
/// More than one instance of a segment in one generated message, each addressed by <c>SEG[n]</c>.
/// </summary>
/// <remarks>
/// The within-message axis, which <see cref="FieldValueMode"/> is not: a cycled field varies a value
/// <em>across</em> messages, so three vitals asked for by cycling come out as three one-observation messages rather
/// than one message carrying three. Every case here that claims a clean verdict asks the validator for it.
/// </remarks>
public class GenerationInstanceTests
{
    #region Non-Public Data Members

    private readonly Hl7MessageGenerator _generator = new();

    private static readonly Hl7Standard Dec =
        new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdDec)]);

    private static readonly Hl7Standard Pam =
        new(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.ItiPamEncounter)]);

    private static readonly Hl7Standard PamIdentity =
        new(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.ItiPamIdentity)]);

    private static readonly Hl7Standard Pix =
        new(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.ItiPix)]);

    private static readonly Hl7Standard Base = new(Hl7Version.V251, []);

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// A field set to one value on every message.
    /// </summary>
    private static GeneratedField Set(string path, string value)
        => new(path, FieldValueMode.Uniform, [value]);

    /// <summary>
    /// Every occurrence of <paramref name="segment"/> in <paramref name="msg"/>, in document order.
    /// </summary>
    private static List<string[]> All(ParsedMessage msg, string segment)
        => msg.Segments.TryGetValue(segment, out List<string[]>? found) ? found : [];

    /// <summary>
    /// The one message <paramref name="spec"/> generates.
    /// </summary>
    private ParsedMessage One(GenerationSpec spec)
    {
        GenerationResult result = _generator.Generate(spec);
        Assert.Empty(result.Warnings);
        return Assert.Single(result.Messages);
    }

    /// <summary>
    /// The refusal <paramref name="spec"/> earns.
    /// </summary>
    private GenerationRefusedException Refused(GenerationSpec spec)
        => Assert.Throws<GenerationRefusedException>(() => _generator.Generate(spec));

    /// <summary>
    /// Each target and type, and every segment it offers more than one of, with the count to ask for: two, or
    /// the most the position admits where that is fewer.
    /// </summary>
    private static IEnumerable<(Hl7Standard Target, string MsgType, RepeatableSegment Offer)> Offers()
    {
        Hl7Standard[] targets =
        [
            Dec,
            new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdAcm)]),
            new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdIpec)]),
            new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdIdco)]),
            new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdPiv)]),
            Pam,
            PamIdentity,
            new(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.ItiPix), new AppliedProfile(IheProfileCatalogue.ItiPamIdentity)]),
            Base,
            Hl7Standard.Default,
        ];

        foreach (Hl7Standard target in targets)
        {
            foreach (string msgType in Hl7MessageStructures.GeneratableTypesFor(target))
            {
                foreach (RepeatableSegment offer in Hl7MessageGenerator.RepeatableSegmentsFor(target, msgType))
                {
                    yield return (target, msgType, offer);
                }
            }
        }
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// Every repeatable segment every target offers, one case each.
    /// </summary>
    /// <remarks>
    /// Read from <see cref="Hl7MessageGenerator.RepeatableSegmentsFor"/> rather than listed, for the reason the
    /// optional-segment theory is: an offer this build cannot honour turns this red the day it is made.
    /// </remarks>
    public static TheoryData<Hl7Standard, string, string> OfferedRepeats()
    {
        TheoryData<Hl7Standard, string, string> data = [];
        foreach ((Hl7Standard target, string msgType, RepeatableSegment offer) in Offers())
        {
            data.Add(target, msgType, offer.Segment);
        }

        return data;
    }

    #endregion

    #region Test Methods

    /// <summary>
    /// Three vital signs in one device report: each observation its own OBX, numbered in order, placed at its own
    /// point in the containment tree, and valued through its own path — and the message validates clean.
    /// </summary>
    [Fact]
    public void ADeviceReportCarriesSeveralObservationsInOneMessage()
    {
        ParsedMessage msg = One(new GenerationSpec
        {
            MsgType = "ORU^R01",
            Standard = Dec,
            Instances = [new SegmentInstances(Hl7Segments.Obx, 3)],
            Fields =
            [
                Set("OBX.3", "147842^MDC_ECG_HEART_RATE^MDC"),
                Set("OBX.5", "72"),
                Set("OBX.6", "264864^MDC_DIM_BEAT_PER_MIN^MDC"),
                Set("OBX[2].3", "150456^MDC_PULS_OXIM_SAT_O2^MDC"),
                Set("OBX[2].5", "97"),
                Set("OBX[2].6", "262688^MDC_DIM_PERCENT^MDC"),
                Set("OBX[3].3", "151562^MDC_RESP_RATE^MDC"),
                Set("OBX[3].5", "16"),
                Set("OBX[3].6", "264928^MDC_DIM_RESP_PER_MIN^MDC"),
            ],
        });

        List<string[]> obx = All(msg, Hl7Segments.Obx);
        Assert.Equal(["1", "2", "3"], obx.Select(o => o[1]));
        Assert.Equal(["1.0.0.1", "1.0.0.2", "1.0.0.3"], obx.Select(o => o[4]));
        Assert.Equal(["72", "97", "16"], obx.Select(o => o[5]));
        Assert.Equal(
            [Hl7Segments.Msh, Hl7Segments.Pid, Hl7Segments.Obr, Hl7Segments.Obx, Hl7Segments.Obx, Hl7Segments.Obx],
            msg.OrderedSegments.Select(s => s.Id));
        Assert.Empty(new Hl7Validator(Dec).Validate(msg));
    }

    /// <summary>
    /// Two next of kin on an admission, under both ITI profiles that publish it: numbered 1 and 2, each valued, and
    /// no finding.
    /// </summary>
    [Theory]
    [MemberData(nameof(AdmissionTargets))]
    public void AnAdmissionCarriesTwoNextOfKin(Hl7Standard target)
    {
        ParsedMessage msg = One(new GenerationSpec
        {
            MsgType = "ADT^A01",
            Standard = target,
            OptionalSegments = ["NK1"],
            Instances = [new SegmentInstances("NK1", 2)],
            Fields = [Set("NK1.2", "Doe^Ann^^^^^L"), Set("NK1[2].2", "Doe^Sam^^^^^L")],
        });

        List<string[]> nk1 = All(msg, "NK1");
        Assert.Equal(["1", "2"], nk1.Select(n => n[1]));
        Assert.Equal(["Doe^Ann^^^^^L", "Doe^Sam^^^^^L"], nk1.Select(n => n[2]));
        Assert.Empty(new Hl7Validator(target).Validate(msg));
    }

    /// <summary>
    /// The targets publishing an admission structure.
    /// </summary>
    public static TheoryData<Hl7Standard> AdmissionTargets()
        => new(Pam, Pix);

    /// <summary>
    /// A link's second patient — which the structure always carried and no path could reach — is reachable.
    /// </summary>
    [Fact]
    public void ALinksSecondPatientCanBeValued()
    {
        ParsedMessage msg = One(new GenerationSpec
        {
            MsgType = "ADT^A24",
            Standard = PamIdentity,
            Fields = [Set("PID[2].5", "Roe^Richard^^^^^L")],
        });

        List<string[]> pid = All(msg, Hl7Segments.Pid);
        Assert.Equal("Doe^Jane^^^^^L", pid[0][5]);
        Assert.Equal("Roe^Richard^^^^^L", pid[1][5]);
        Assert.Empty(new Hl7Validator(PamIdentity).Validate(msg));
    }

    /// <summary>
    /// With no profile publishing the structure, the base standard's own repeating observation group is what
    /// admits a panel of results.
    /// </summary>
    [Fact]
    public void ALabPanelCarriesSeveralResultsUnderTheBaseStandard()
    {
        ParsedMessage msg = One(new GenerationSpec
        {
            MsgType = "ORU^R01",
            Standard = Base,
            Instances = [new SegmentInstances(Hl7Segments.Obx, 3)],
            Fields =
            [
                Set("OBX.3", "718-7^Hemoglobin^LN"),
                Set("OBX[2].3", "6690-2^Leukocytes^LN"),
                Set("OBX[3].3", "777-3^Platelets^LN"),
            ],
        });

        List<string[]> obx = All(msg, Hl7Segments.Obx);
        Assert.Equal(["1", "2", "3"], obx.Select(o => o[1]));
        Assert.Equal(["718-7^Hemoglobin^LN", "6690-2^Leukocytes^LN", "777-3^Platelets^LN"], obx.Select(o => o[3]));
        Assert.DoesNotContain(new Hl7Validator(Base).Validate(msg), r => r.Severity == Severity.Error);
    }

    /// <summary>
    /// A position is held to what its structure admits: [PCD-01] allows three next of kin, so a fourth is refused
    /// and the refusal says what the most is.
    /// </summary>
    [Fact]
    public void MoreInstancesThanThePositionAdmitsAreRefused()
    {
        GenerationRefusedException ex = Refused(new GenerationSpec
        {
            MsgType = "ORU^R01",
            Standard = Dec,
            OptionalSegments = ["NK1"],
            Instances = [new SegmentInstances("NK1", 4)],
        });

        Assert.Equal("InstancesNotAdmitted", ex.Kind);
        Assert.Contains("at most 3", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A segment the base standard does not repeat is refused as a repeat even where no profile is there to say
    /// so — an admission carries one patient.
    /// </summary>
    [Fact]
    public void ASegmentTheBaseStandardDoesNotRepeatIsRefused()
        => Assert.Equal(
            "InstancesNotAdmitted",
            Refused(new GenerationSpec
            {
                MsgType = "ADT^A01",
                Standard = Base,
                Instances = [new SegmentInstances(Hl7Segments.Pid, 2)],
            }).Kind);

    /// <summary>
    /// A segment the structure map already names twice has its second instance already, as <c>PID[2]</c>; a count
    /// there would contradict the structure rather than extend it.
    /// </summary>
    [Fact]
    public void InstancesOfASegmentTheStructureAlreadyRepeatsAreRefused()
    {
        GenerationRefusedException ex = Refused(new GenerationSpec
        {
            MsgType = "ADT^A24",
            Standard = PamIdentity,
            Instances = [new SegmentInstances(Hl7Segments.Pid, 3)],
        });

        Assert.Equal("InstancesOfUncarriedSegment", ex.Kind);
        Assert.Contains("PID[2]", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The two axes compose: the count is per message, and a cycled path into a later instance varies that
    /// instance across the set while the first stays as generated.
    /// </summary>
    [Fact]
    public void InstancesWithinAMessageComposeWithCyclingAcrossTheSet()
    {
        GenerationResult result = _generator.Generate(new GenerationSpec
        {
            MsgType = "ORU^R01",
            Standard = Dec,
            Count = 3,
            Instances = [new SegmentInstances(Hl7Segments.Obx, 2)],
            Fields = [new GeneratedField("OBX[2].5", FieldValueMode.Cycle, ["80", "81", "82"])],
        });

        Assert.Equal(3, result.Messages.Count);
        Assert.All(result.Messages, m => Assert.Equal("72", All(m, Hl7Segments.Obx)[0][5]));
        Assert.Equal(["80", "81", "82"], result.Messages.Select(m => All(m, Hl7Segments.Obx)[1][5]));
    }

    /// <summary>
    /// A local segment repeats where it stands, and a path reaches each instance.
    /// </summary>
    [Fact]
    public void ALocalSegmentRepeatsInPlace()
    {
        ParsedMessage msg = One(new GenerationSpec
        {
            Standard = Targets.ItiCommonV26,
            MsgType = "ADT^A01",
            LocalSegments = ["ZXT", "ZYT"],
            Instances = [new SegmentInstances("ZXT", 2)],
            Fields = [Set("ZXT.1", "first"), Set("ZXT[2].1", "second")],
        });

        Assert.Equal(["ZXT", "ZXT", "ZYT"], msg.OrderedSegments.Skip(4).Select(s => s.Id));
        Assert.Equal(["first", "second"], All(msg, "ZXT").Select(z => z[1]));
    }

    /// <summary>
    /// A count of one is the message as it always was.
    /// </summary>
    [Fact]
    public void ACountOfOneChangesNothing()
    {
        GenerationSpec plain = new() { MsgType = "ORU^R01", Standard = Dec, StartAt = DateTimeOffset.UnixEpoch };
        string without = One(plain).Raw;
        string with = One(plain with { Instances = [new SegmentInstances(Hl7Segments.Obx, 1)] }).Raw;

        // MSH-10 carries a per-run id, so the comparison is of everything after it.
        Assert.Equal(without[without.IndexOf('\r', StringComparison.Ordinal)..], with[with.IndexOf('\r', StringComparison.Ordinal)..]);
    }

    /// <summary>
    /// What is on offer, pinned as literals: an observation without bound under DEC and the base standard alike,
    /// next of kin up to [PCD-01]'s three, and nothing under the base standard that it does not repeat.
    /// </summary>
    [Fact]
    public void TheOfferStatesEachRepeatableSegmentAndItsBound()
    {
        IReadOnlyList<RepeatableSegment> dec = Hl7MessageGenerator.RepeatableSegmentsFor(Dec, "ORU^R01");
        Assert.Contains(new RepeatableSegment(Hl7Segments.Obx, null), dec);
        Assert.Contains(new RepeatableSegment("NK1", 3), dec);
        Assert.DoesNotContain(dec, r => r.Segment == Hl7Segments.Pid);
        Assert.DoesNotContain(dec, r => r.Segment == Hl7Segments.Obr);

        Assert.Equal(
            [new RepeatableSegment(Hl7Segments.Obx, null)],
            Hl7MessageGenerator.RepeatableSegmentsFor(Base, "ORU^R01"));
        Assert.Empty(Hl7MessageGenerator.RepeatableSegmentsFor(Base, "ADT^A01"));
        Assert.Contains(new RepeatableSegment("NK1", null), Hl7MessageGenerator.RepeatableSegmentsFor(Pam, "ADT^A01"));
    }

    /// <summary>
    /// Every repeat any target offers generates twice over, and still validates — with no finding at all where a
    /// profile publishes the structure, and no Error where only the base standard applies.
    /// </summary>
    [Theory]
    [MemberData(nameof(OfferedRepeats))]
    public void EveryOfferedRepeatGeneratesAndValidates(Hl7Standard target, string msgType, string segment)
    {
        bool optional = Hl7MessageGenerator.OptionalSegmentsFor(target, msgType).Contains(segment);
        ParsedMessage msg = One(new GenerationSpec
        {
            MsgType = msgType,
            Standard = target,
            OptionalSegments = optional ? [segment] : [],
            Instances = [new SegmentInstances(segment, 2)],
        });

        Assert.Equal(2, All(msg, segment).Count);

        // Held to the verdict the single-instance message earns rather than to a fixed one: under a profile that
        // is no finding at all, and under the base standard the notes a base message already draws are not this
        // feature's to answer for — but a second instance adds nothing to either, and never an Error.
        ParsedMessage single = One(new GenerationSpec
        {
            MsgType = msgType,
            Standard = target,
            OptionalSegments = optional ? [segment] : [],
        });
        Hl7Validator validator = new(target);
        IReadOnlyList<ValidationResult> findings = validator.Validate(msg);
        Assert.DoesNotContain(findings, r => r.Severity == Severity.Error);
        if (validator.Validate(single).Count == 0)
        {
            Assert.Empty(findings);
        }
    }

    /// <summary>
    /// The theory above ranges over a corpus worth ranging over — a floor, for the reason the optional-segment
    /// theory keeps one.
    /// </summary>
    [Fact]
    public void TheRepeatTheoryRangesOverEveryKindOfTarget()
    {
        List<(Hl7Standard Target, string MsgType, RepeatableSegment Offer)> offers = [.. Offers()];

        Assert.True(offers.Count >= 10, $"Only {offers.Count} repeatable segments offered in all.");
        Assert.Contains(offers, o => o.Target == Base);
        Assert.Contains(offers, o => o.Target == Dec);
        Assert.Contains(offers, o => o.Target == Pam);
    }

    /// <summary>
    /// The base standard's repeats never admit more than a profile the generator builds the same type for, so a
    /// repeat that holds under the base standard holds under the profile that shapes the same message.
    /// </summary>
    /// <remarks>
    /// Scoped to the profiles a target applying them would <em>generate</em> the type for, because a profile is
    /// free to narrow the base standard and some do: PCIM's [DEV-51] requires two PRT in every observation group, so
    /// a lone OBX is not a whole instance there. That target is never offered <c>ORU^R01</c> — it is DEC's shape
    /// the map holds — so it is no evidence either way about the base repeat.
    /// </remarks>
    [Fact]
    public void TheBaseRepeatsNeverExceedAProfileThatShapesTheSameType()
    {
        int compared = 0;
        foreach (string msgType in Hl7MessageStructures.GeneratableTypes)
        {
            IReadOnlyList<string> required = Hl7MessageStructures.RequiredSegments(msgType)!;
            foreach (RepeatableSegment offer in Hl7MessageGenerator.RepeatableSegmentsFor(Base, msgType))
            {
                foreach (IheMessageProfile profile in IheMessageProfiles.All.Where(p =>
                    string.Equals(Hl7MessageStructures.KeyOf(p.MessageType, '^'), msgType, StringComparison.OrdinalIgnoreCase)))
                {
                    IheProfileInfo info = IheProfileCatalogue.Find(profile.ProfileId)!;
                    Hl7Standard target = new(info.DefinedOverVersion ?? Hl7Version.V251, [new AppliedProfile(info.Id)]);
                    if (!Hl7MessageStructures.GeneratableTypesFor(target).Contains(msgType, StringComparer.OrdinalIgnoreCase)
                        || !profile.TryReadInstanceCapacities(required, [], out IReadOnlyDictionary<string, int?> capacities))
                    {
                        continue;
                    }

                    int? profiled = capacities[offer.Segment];
                    Assert.True(
                        profiled is null || (offer.MaxInstances is not null && offer.MaxInstances <= profiled),
                        $"{msgType} {offer.Segment}: base admits "
                        + $"{offer.MaxInstances?.ToString(CultureInfo.InvariantCulture) ?? "any"}, "
                        + $"{profile.ProfileId} admits {profiled}.");
                    compared++;
                }
            }
        }

        // DEC's ORU^R01 and ACM's ORU^R40 at least, so the loop above is not vacuously green.
        Assert.True(compared >= 2, $"Only {compared} base repeats had a profile to compare with.");
    }

    #endregion
}
