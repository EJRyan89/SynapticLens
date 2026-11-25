using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// A finding says which occurrence of its segment it is about, so a defect repeated down an observation list can
/// be told apart row by row.
/// </summary>
/// <remarks>
/// The defect that prompted this was three findings reading <c>OBX.3 '' is not a numeric MDC code.</c> — same
/// rule, same field, three different segments, and nothing to distinguish them. Device messages carry twenty or
/// more OBX segments, so that is the normal case rather than an edge.
/// <para>
/// A unit suite. Which occurrence a finding names is a contract with our own readers, not something a standard
/// mandates — the same call <c>RequirementSource</c> makes for the rule ids themselves.
/// </para>
/// </remarks>
public class FindingSegmentOccurrenceTests
{
    #region Non-Public Data Members

    private static readonly Hl7Standard Dec =
        new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdDec)]);

    // Three observations, each naming a code the nomenclature does not define while declaring MDC. One defect
    // per row, identical in every respect except which row it is.
    private const string ThreeBadObservations =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
        + "PID|1||X\rOBR|1\r"
        + "OBX|1|NM|999999901^MDC_NOT_A_TERM^MDC|1.0.0.1|1|266016^MDC_DIM_MMHG^MDC\r"
        + "OBX|2|NM|999999902^MDC_NOT_A_TERM^MDC|1.0.0.2|2|266016^MDC_DIM_MMHG^MDC\r"
        + "OBX|3|NM|999999903^MDC_NOT_A_TERM^MDC|1.0.0.3|3|266016^MDC_DIM_MMHG^MDC";

    #endregion

    #region Non-Public Properties/Methods

    private static IReadOnlyList<ValidationResult> ValidateUnderDec(string raw)
        => new Hl7Validator(Dec).Validate(new Hl7Parser().Parse(raw, 0));

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// The same defect on three segments of one name is three findings that name three different occurrences.
    /// </summary>
    [Fact]
    public void OneDefectPerSegmentIsThreeFindingsNamingThreeOccurrences()
    {
        int[] occurrences =
        [
            .. ValidateUnderDec(ThreeBadObservations)
                .Where(r => r.RuleName == ValidationRules.MdcUnknownCode && r.Segment == Hl7Segments.Obx)
                .Select(r => r.SegmentOccurrence ?? 0),
        ];

        Assert.Equal([1, 2, 3], occurrences);
    }

    /// <summary>
    /// A segment reported <em>missing</em> names no occurrence, because there is none to name.
    /// </summary>
    [Fact]
    public void AMissingSegmentNamesNoOccurrence()
    {
        ValidationResult v = Assert.Single(
            ValidateUnderDec("MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|MSG1|P|2.6\rPID|1||X"),
            r => r.RuleName == ValidationRules.RequiredSegment && r.Segment == Hl7Segments.Pv1);

        Assert.Null(v.SegmentOccurrence);
    }

    /// <summary>
    /// Every finding about a segment the message actually carries names an occurrence, and that occurrence
    /// indexes a segment of that name.
    /// </summary>
    /// <remarks>
    /// The guard against a forgotten call site, and the reason this change needed one: a site left passing null
    /// is invisible — the finding still renders, just without the part that locates it.
    /// <para>
    /// <b>Its reach is its corpus, and that is not a formality.</b> Planting a wrong occurrence while writing
    /// this caught nothing the first time, because the site planted was a branch no fixture below entered — two
    /// rules share the <c>MDC-UnknownCode</c> id, one for a code the nomenclature does not define and one for a
    /// code that is not a number, and only the first was covered. The second is the branch that produced the
    /// three indistinguishable rows this whole change exists for, so it is now the first fixture. Adding a rule
    /// means adding a message that reaches it.
    /// </para>
    /// </remarks>
    [Theory]
    [MemberData(nameof(MessagesWithFindings))]
    public void EveryFindingAboutAPresentSegmentNamesItsOccurrence(string label, string raw)
    {
        ParsedMessage parsed = new Hl7Parser().Parse(raw, 0);
        IReadOnlyList<ValidationResult> results = new Hl7Validator(Dec).Validate(parsed);
        List<string> unlocated = [];

        foreach (ValidationResult r in results)
        {
            if (!parsed.Segments.TryGetValue(r.Segment, out List<string[]>? present))
            {
                continue; // a segment the message does not carry has no occurrence to name
            }

            if (r.SegmentOccurrence is not int occurrence)
            {
                unlocated.Add($"{r.RuleName} on {r.Segment} names no occurrence");
            }
            else if (occurrence < 1 || occurrence > present.Count)
            {
                unlocated.Add($"{r.RuleName} names {r.Segment}[{occurrence}] of {present.Count}");
            }
        }

        // An in-range number is not enough on its own: a site hard-coding 1 is in range on every message, which
        // is exactly what a forgotten site looks like. Findings alike in every other respect must therefore be
        // told apart by this one — that is the whole property being bought.
        foreach (IGrouping<(string, string, int?), ValidationResult> alike in
            results.GroupBy(r => (r.RuleName, r.Segment, r.FieldIndex)))
        {
            int distinct = alike.Select(r => r.SegmentOccurrence).Distinct().Count();
            if (distinct != alike.Count())
            {
                unlocated.Add(
                    $"{alike.Count()} findings of {alike.Key} share {distinct} occurrence(s)");
            }
        }

        Assert.True(unlocated.Count == 0, $"{label}: {string.Join("; ", unlocated)}");
    }

    public static TheoryData<string, string> MessagesWithFindings()
        => new()
        {
            { "three unknown observation codes", ThreeBadObservations },
            {
                // The motivating case, verbatim in shape: three observations whose identifier declares MDC and
                // carries no code at all, which produced three findings reading "OBX.3 '' is not a numeric MDC
                // code." with nothing to tell them apart.
                "three observations with no code at all",
                "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
                    + "PID|1||X\rOBR|1\r"
                    + "OBX|1|NM|^MDC_ATTR_SAMPLE_RATE^MDC|1.0.0.1|50\r"
                    + "OBX|2|NM|^MDC_ATTR_SAMPLE_RATE^MDC|1.0.0.2|50\r"
                    + "OBX|3|NM|^MDC_ATTR_SAMPLE_RATE^MDC|1.0.0.3|50"
            },
            {
                // Defects spread across several segment names, so the guard is not just about OBX.
                "defects across segments",
                "MSH|^~\\&|App|Fac|R|RF|NOTADATE||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
                    + "PID|1||X\rOBR|1\r"
                    + "OBX|A|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC|notapath|120|266016^MDC_DIM_MMHG^MDC\r"
                    + "OBX|2|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC|1.0.0.1|120|266016^MDC_DIM_MMHG^MDC"
            },
            {
                // A duplicate sub-id: the second OBX is the offender, so the finding must not name the first.
                "duplicate sub-id on the second observation",
                "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
                    + "PID|1||X\rOBR|1\r"
                    + "OBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC|1.0.0.1|120|266016^MDC_DIM_MMHG^MDC\r"
                    + "OBX|2|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC|1.0.0.1|121|266016^MDC_DIM_MMHG^MDC"
            },
        };

    /// <summary>
    /// A defect on the second of two identical observations is reported against the second.
    /// </summary>
    /// <remarks>
    /// The guard above would pass if every finding simply said <c>1</c>, since 1 is always in range. This is the
    /// half that says the number is the right one.
    /// </remarks>
    [Fact]
    public void TheOffendingOccurrenceIsTheOneReported()
    {
        ValidationResult v = Assert.Single(
            ValidateUnderDec(
                "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
                    + "PID|1||X\rOBR|1\r"
                    + "OBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC|1.0.0.1|120|266016^MDC_DIM_MMHG^MDC\r"
                    + "OBX|2|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC|1.0.0.1|121|266016^MDC_DIM_MMHG^MDC"),
            r => r.RuleName == ValidationRules.ObxSubIdDuplicate);

        Assert.Equal(2, v.SegmentOccurrence);
    }

    /// <summary>
    /// An observation value in the wrong form names which OBX carries it, counting only OBX segments.
    /// </summary>
    /// <remarks>
    /// The OBX-5 walk counts occurrences itself rather than reading them from the shared numbering, so it is the
    /// one walk that could count the wrong segments. The OBR ahead of the observations must not be counted, and
    /// the clean OBX must be.
    /// </remarks>
    [Fact]
    public void AnObservationValueFindingCountsOnlyObservations()
    {
        ValidationResult v = Assert.Single(
            new Hl7Validator().Validate(new Hl7Parser().Parse(
                "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6\r"
                    + "PID|1||X\rOBR|1\r"
                    + "OBX|1|NM|150456^MDC_PULS_OXIM_SAT_O2^MDC||98\r"
                    + "OBX|2|NM|150456^MDC_PULS_OXIM_SAT_O2^MDC||not-a-number", 0)),
            r => r.RuleName == ValidationRules.ObxValueForm);

        Assert.Equal(2, v.SegmentOccurrence);
    }

    /// <summary>
    /// An unknown segment id repeated down a message is one finding per occurrence, each naming its own.
    /// </summary>
    [Fact]
    public void AnUnknownSegmentNamesEachOfItsOccurrences()
    {
        int[] occurrences =
        [
            .. new Hl7Validator().Validate(new Hl7Parser().Parse(
                    "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A28|MSG1|P|2.6\rEVN|A28|20240101120000\rPID|1||X\r"
                        + "QQQ|1\rQQQ|2", 0))
                .Where(r => r.RuleName == ValidationRules.SegmentUnknown)
                .Select(r => r.SegmentOccurrence ?? 0),
        ];

        Assert.Equal([1, 2], occurrences);
    }
    /// <summary>
    /// A field-level finding on a repeated segment names the occurrence it was found on.
    /// </summary>
    /// <remarks>
    /// The three table rules that read fields share one walk, and its count is what every such finding carries.
    /// PID-1 is an <c>SI</c> of at most four characters in v2.6, so the second patient's five-digit set id is
    /// the one over-length value in the message.
    /// </remarks>
    [Fact]
    public void AFieldFindingOnARepeatedSegmentNamesItsOccurrence()
    {
        ValidationResult v = Assert.Single(
            new Hl7Validator().Validate(new Hl7Parser().Parse(
                "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A28|MSG1|P|2.6\rEVN|A28|20240101120000\r"
                    + "PID|1||X\rPID|12345||Y", 0)),
            r => r.RuleName == ValidationRules.FieldLength && r.Segment == Hl7Segments.Pid);

        Assert.Equal(2, v.SegmentOccurrence);
        Assert.Equal(1, v.FieldIndex);
    }
    #endregion
}
