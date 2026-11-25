using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// When a message cannot be resolved against its profile's published structure, the validator says so.
/// </summary>
/// <remarks>
/// A silent fall from positional checking to name-keyed checking would give a message the matcher cannot resolve
/// <em>fewer</em> checks and no indication of it — a quieter report for a worse message.
/// <para>
/// The finding is a <b>Warning</b> and worded as a diagnostic rather than a verdict, because a failure to resolve
/// has three causes this build cannot tell apart: the message really does not fit the structure, the matcher does
/// not cover its shape, or the structure needs the backtracking <c>Consume</c> deliberately does not do. Calling
/// it an error would claim the first when it might be the third — and a locally-defined Z-segment, which is
/// legitimate, resolves to nothing here too.
/// </para>
/// <para>
/// These live in the unit suite rather than the conformance suite on purpose: a statement about <em>our</em>
/// ability to resolve a message is a design choice, not an externally-defined requirement. The calibration that
/// matters — the profile publisher's own reference message resolving cleanly — is already covered in the
/// conformance suite, whose reference-message test asserts that no rule named <c>Profile-*</c> fires on it.
/// </para>
/// </remarks>
public class ProfileStructureResolutionTests
{
    #region Non-Public Data Members

    private const string UnresolvedRule = "Profile-StructureUnresolved";

    private static readonly Hl7Standard Dec =
        new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdDec)]);

    // A PCD-01 whose segments all appear in the published structure, in an order it accepts.
    private const string ResolvableOru =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
        + "PID|1||X\rOBR|1\rOBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC||120|266016^MDC_DIM_MMHG^MDC";

    // The same message with an EVN spliced in. EVN belongs to no position in ORU_R01 at all, so the matcher
    // stops there — an unambiguous "fits nowhere" rather than an ordering judgement call.
    private const string OruWithAnUnplaceableSegment =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
        + "PID|1||X\rEVN|A01|20240101120000\rOBR|1\r"
        + "OBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC||120|266016^MDC_DIM_MMHG^MDC";

    // Unplaceable *and* carrying a defect the name-keyed pass reports: PD1 is marked unsupported at every
    // position the profile places it, so it is reported wherever it sits.
    private const string OruUnplaceableAndCarryingAnUnsupportedSegment =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
        + "PID|1||X\rPD1|1\rEVN|A01|20240101120000\rOBR|1\r"
        + "OBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC||120|266016^MDC_DIM_MMHG^MDC";

    // The same message with its visit stated before the patient it belongs to. PV1 opens no group in ORU_R01 —
    // only PID does — so it lands nowhere, and unlike EVN it is a segment the profile does place.
    private const string OruWithAVisitBeforeItsPatient =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
        + "PV1|1|I|WARD\rPID|1||X\rOBR|1\r"
        + "OBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC||120|266016^MDC_DIM_MMHG^MDC";

    // A locally defined segment between the order and its observation: a place HL7 permits one, and one no
    // structure can say which group it belongs to.
    private const string OruWithALocalSegmentBeforeItsObservation =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
        + "PID|1||X\rOBR|1\rZZZ|1|local\r"
        + "OBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC||120|266016^MDC_DIM_MMHG^MDC";

    #endregion

    #region Non-Public Properties/Methods

    private static IReadOnlyList<ValidationResult> ValidateUnderDec(string raw)
        => new Hl7Validator(Dec).Validate(new Hl7Parser().Parse(raw, 0));

    /// <summary>
    /// The findings that report where resolution stopped, as opposed to what the message got wrong.
    /// </summary>
    private static bool IsStructural(ValidationResult result)
        => result.RuleName is "Profile-LocalSegment" or "Profile-SegmentOrder" or UnresolvedRule;

    /// <summary>
    /// A finding only the positional pass makes: OBX-4 required of an observation-group OBX, which the name-keyed
    /// pass cannot state because DEC maps OBX to three definitions.
    /// </summary>
    private static bool IsPositionalOnly(ValidationResult result)
        => result is { RuleName: "Profile-FieldRequired", Segment: "OBX", FieldIndex: 4 };

    /// <summary>
    /// A total ordering over findings, so two reports can be compared as sets of the same findings.
    /// </summary>
    private static string Describe(ValidationResult result)
        => $"{result.RuleName}|{result.Segment}|{result.SegmentOccurrence}|{result.FieldIndex}|{result.Detail}";

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void AMessageTheStructureAcceptsIsNotReportedAsUnresolved()
        => Assert.DoesNotContain(ValidateUnderDec(ResolvableOru), r => r.RuleName == UnresolvedRule);

    /// <summary>
    /// A locally defined segment is reported apart from a segment that simply does not belong here.
    /// </summary>
    /// <remarks>
    /// The distinction the two rules exist for, and the only one the measurement supports. HL7 reserves the
    /// <c>Z</c> prefix for local use, so <c>ZZZ</c> in an <c>ORU^R01</c> is conformant and its finding is about
    /// how much could be checked. <c>EVN</c> is not reserved and not in the profile — a segment that does not
    /// belong in this message — and stays with the unresolved rule, which is the population that could still be
    /// argued into an Error.
    /// <para>
    /// Both are asserted in one test because it is the *pair* that is the guarantee: reporting them under one
    /// id, or under two that do not divide this way, are both regressions this catches and neither assertion
    /// catches alone. Absent the split, a Z-segment was reported exactly as a misordered message was — measured
    /// at 11 of 11 reference messages, which is why promoting the rule was blocked.
    /// </para>
    /// </remarks>
    [Fact]
    public void ALocallyDefinedSegmentIsToldApartFromOneThatDoesNotBelong()
    {
        ValidationResult local = Assert.Single(
            ValidateUnderDec(ResolvableOru + "\rZZZ|1|local"),
            r => r.RuleName == "Profile-LocalSegment");
        Assert.Equal("ZZZ", local.Segment);
        Assert.Equal(Severity.Warning, local.Severity);

        // The same message shape with a standard segment the profile does not use is *not* excused.
        Assert.DoesNotContain(
            ValidateUnderDec(OruWithAnUnplaceableSegment), r => r.RuleName == "Profile-LocalSegment");
        Assert.Single(ValidateUnderDec(OruWithAnUnplaceableSegment), r => r.RuleName == UnresolvedRule);
    }

    [Fact]
    public void AMessageTheStructureCannotPlaceIsReported()
    {
        ValidationResult v = Assert.Single(
            ValidateUnderDec(OruWithAnUnplaceableSegment), r => r.RuleName == UnresolvedRule);

        // Naming where resolution stopped is the difference between an actionable diagnostic and "something is
        // wrong somewhere" — and the matcher is the only thing that knows the position.
        Assert.Equal("EVN", v.Segment);
        Assert.Equal(Severity.Warning, v.Severity);
    }

    /// <summary>
    /// The four things that can be said about the segment resolution stopped at, and only one is a verdict.
    /// </summary>
    /// <remarks>
    /// Asserted together because the division is the guarantee, and each case is defined by what the other three
    /// are not. Reporting all four under one id, or drawing the lines anywhere else, passes every individual
    /// assertion below taken alone.
    /// <list type="bullet">
    /// <item><c>ZZZ</c> — locally defined and unknown to the structure: a Warning about coverage.</item>
    /// <item><c>SFT</c> — unsupported everywhere DEC places it, so the unsupported rule owns the defect and the
    /// structural finding stays a Warning rather than counting it twice.</item>
    /// <item><c>PV1</c> — a segment DEC does place, before the <c>PID</c> that opens its group: the ordering
    /// Error.</item>
    /// <item><c>EVN</c> — a name the structure never mentions and is not locally defined: still a Warning,
    /// because a profile export that under-models a segment looks exactly like this.</item>
    /// </list>
    /// </remarks>
    [Fact]
    public void OnlyASegmentTheProfilePlacesElsewhereIsAVerdictOnTheMessage()
    {
        ValidationResult local = Assert.Single(
            ValidateUnderDec(ResolvableOru + "\rZZZ|1|local"), IsStructural);
        Assert.Equal("Profile-LocalSegment", local.RuleName);
        Assert.Equal(Severity.Warning, local.Severity);

        ValidationResult unsupported = Assert.Single(
            ValidateUnderDec(ResolvableOru + "\rSFT|Vendor"), IsStructural);
        Assert.Equal(UnresolvedRule, unsupported.RuleName);
        Assert.Equal(Severity.Warning, unsupported.Severity);

        ValidationResult misordered = Assert.Single(ValidateUnderDec(OruWithAVisitBeforeItsPatient), IsStructural);
        Assert.Equal("Profile-SegmentOrder", misordered.RuleName);
        Assert.Equal("PV1", misordered.Segment);
        Assert.Equal(Severity.Error, misordered.Severity);

        ValidationResult foreign = Assert.Single(ValidateUnderDec(OruWithAnUnplaceableSegment), IsStructural);
        Assert.Equal(UnresolvedRule, foreign.RuleName);
        Assert.Equal("EVN", foreign.Segment);
        Assert.Equal(Severity.Warning, foreign.Severity);
    }

    /// <summary>
    /// The name-keyed pass still runs when resolution fails; the warning is added to it, not substituted for it.
    /// </summary>
    /// <remarks>
    /// Worth its own test because the plausible mistake is raising the warning and returning, which every other
    /// test here would still pass — and which would take away the only checking such a message gets.
    /// </remarks>
    [Fact]
    public void TheNameKeyedChecksStillRunWhenResolutionFails()
    {
        IReadOnlyList<ValidationResult> results =
            ValidateUnderDec(OruUnplaceableAndCarryingAnUnsupportedSegment);

        Assert.Contains(results, r => r.RuleName == UnresolvedRule);
        Assert.Contains(results, r => r.RuleName == "Profile-SegmentNotSupported" && r.Segment == "PD1");
    }

    /// <summary>
    /// A run of locally defined segments at the end of a message leaves every other finding exactly as it was.
    /// </summary>
    /// <remarks>
    /// The property the local tail is excluded for, stated as an equivalence rather than as a list of rules that
    /// happen to fire: the message with its tail is judged as the message without it, plus one finding saying the
    /// tail itself was not checked against the profile. Before, the tail made the whole message unplaceable, so an
    /// observation-group OBX missing OBX-4 — a claim only the positional pass can make, since OBX resolves to three
    /// definitions — went unreported the moment a Z-segment was appended.
    /// <para>
    /// The guard on the untailed message is what keeps the equivalence from passing vacuously: if the fixture
    /// stopped carrying a positional finding, both sides would be equal for the wrong reason.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("\rZZZ|1|local")]
    [InlineData("\rZZZ|1\rZZA|2\rZZZ|3")]
    public void ATrailingRunOfLocalSegmentsLeavesEveryOtherFindingAsItWas(string tail)
    {
        IReadOnlyList<ValidationResult> untailed = ValidateUnderDec(ResolvableOru);
        Assert.Contains(untailed, IsPositionalOnly);

        IReadOnlyList<ValidationResult> tailed = ValidateUnderDec(ResolvableOru + tail);

        ValidationResult local = Assert.Single(tailed, IsStructural);
        Assert.Equal("Profile-LocalSegment", local.RuleName);
        Assert.Equal("ZZZ", local.Segment);
        Assert.Equal(1, local.SegmentOccurrence);
        Assert.Equal(Severity.Warning, local.Severity);
        Assert.Equal(
            untailed.OrderBy(Describe, StringComparer.Ordinal),
            tailed.Where(r => r != local).OrderBy(Describe, StringComparer.Ordinal));
    }

    /// <summary>
    /// The finding for a trailing local segment does not claim the message was checked by name alone.
    /// </summary>
    /// <remarks>
    /// The two cases share a rule id and differ in what was actually run, and the detail is the only place a
    /// reader learns which. Saying "only the checks that hold wherever a segment sits were run" after the
    /// positional pass did run would be the quieter-report mistake in the other direction.
    /// </remarks>
    [Fact]
    public void ATrailingLocalSegmentIsNotDescribedAsAStandDown()
    {
        ValidationResult tailed = Assert.Single(
            ValidateUnderDec(ResolvableOru + "\rZZZ|1"), r => r.RuleName == "Profile-LocalSegment");
        ValidationResult midMessage = Assert.Single(
            ValidateUnderDec(OruWithALocalSegmentBeforeItsObservation), r => r.RuleName == "Profile-LocalSegment");

        Assert.DoesNotContain("wherever a segment sits", tailed.Detail, StringComparison.Ordinal);
        Assert.Contains("wherever a segment sits", midMessage.Detail, StringComparison.Ordinal);

        // And it says what did happen: which segment went unchecked, and that the rest was checked in place.
        Assert.StartsWith("ZZZ is a locally defined segment", tailed.Detail, StringComparison.Ordinal);
        Assert.EndsWith("the segments before it were checked where they sit.", tailed.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A locally defined segment anywhere but the end still stands the structure down, as it did.
    /// </summary>
    /// <remarks>
    /// HL7 v2.6 §2.11.3 allows a Z-segment inside a segment group, so the message is conformant — but which group
    /// it sits in is exactly what the matcher cannot say, and a placement that guessed would be the partial
    /// assignment the all-or-nothing rule exists to refuse. A trailing local segment after it does not rescue the
    /// message: the finding still names the one resolution stopped at.
    /// </remarks>
    [Fact]
    public void ALocalSegmentBeforeTheEndStillStandsTheStructureDown()
    {
        IReadOnlyList<ValidationResult> results = ValidateUnderDec(OruWithALocalSegmentBeforeItsObservation + "\rZZA|1");

        ValidationResult local = Assert.Single(results, IsStructural);
        Assert.Equal("Profile-LocalSegment", local.RuleName);
        Assert.Equal("ZZZ", local.Segment);
        Assert.DoesNotContain(results, IsPositionalOnly);
    }

    /// <summary>
    /// A Z-prefixed segment the profile itself places is not a local tail, and is judged where it sits.
    /// </summary>
    /// <remarks>
    /// IHE PAM [ITI-31] defines <c>ZBE</c> and places it after the visit. The Z prefix says only that HL7 will not
    /// define the id; a profile that does is entitled to position it, so a ZBE stranded after an OBX is the
    /// ordering defect it would be under any other name.
    /// </remarks>
    [Fact]
    public void AZSegmentTheProfilePlacesIsNotExcusedAsLocal()
    {
        const string AdmitWithAMovementAfterItsObservation =
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01^ADT_A01|MSG1|P|2.5\r"
            + "EVN||20240101120000\rPID|||X^^^MRN||Doe^Jane\rPV1||I\rOBX|1|NM|HR||72\rZBE|1";
        Hl7Standard pam = new(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.ItiPamEncounter)]);

        IReadOnlyList<ValidationResult> results =
            new Hl7Validator(pam).Validate(new Hl7Parser().Parse(AdmitWithAMovementAfterItsObservation, 0));

        Assert.DoesNotContain(results, r => r.RuleName == "Profile-LocalSegment");
        Assert.Contains(results, r => r.RuleName == "Profile-SegmentOrder" && r.Segment == "ZBE");
    }

    #endregion
}
