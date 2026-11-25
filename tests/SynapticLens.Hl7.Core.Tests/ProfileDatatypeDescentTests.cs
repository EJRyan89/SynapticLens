using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// The descent through a field's data type definition, which reads one separator per level: components of the
/// field, then subcomponents of a component.
/// </summary>
/// <remarks>
/// A unit suite rather than a conformance one: <em>that</em> a profile's component bindings are enforced is the
/// conformance claim, already made there. This is about the mechanism reaching the elements it says it reaches,
/// which is ours to get right.
/// <para>
/// Written because the primitive data type rule rides this descent. A value read one level too shallow is
/// invisible to a usage or value set check — it silently matches nothing — but a type check judges whatever it is
/// handed, so <c>1.5&amp;mL</c> read as one lump would be reported as a malformed number.
/// </para>
/// </remarks>
public class ProfileDatatypeDescentTests
{
    #region Non-Public Data Members

    private static readonly Hl7Standard Dec =
        new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdDec)]);

    // A PCD-01 the matcher places, whose PID-3 carries an assigning authority written out in full. PID-3 is CX,
    // CX.4 is HD, and HD.3 is bound to HL70301 — two levels below the field, and the deepest binding the
    // profile states.
    private const string OruWithAssigningAuthority =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
        + "PID|1||X^^^NIST&1.2.3.4&{0}^PI\rOBR|1\r"
        + "OBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC||120|266016^MDC_DIM_MMHG^MDC";

    #endregion

    #region Non-Public Properties/Methods

    private static IReadOnlyList<ValidationResult> ValidateUnderDec(string universalIdType)
        => new Hl7Validator(Dec).Validate(
            new Hl7Parser().Parse(
                OruWithAssigningAuthority.Replace("{0}", universalIdType, StringComparison.Ordinal), 0));

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// A value set bound two levels below the field is checked against the subcomponent it names.
    /// </summary>
    [Fact]
    public void ASubcomponentBindingIsReadFromItsOwnSubcomponent()
    {
        ValidationResult v = Assert.Single(
            ValidateUnderDec("BOGUS"), r => r.RuleName == "Profile-CodeNotInValueSet");

        Assert.Equal("PID", v.Segment);
        Assert.Contains("BOGUS", v.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// And the same element carrying a code the set does list reports nothing — so the test above is reading the
    /// subcomponent rather than failing on the lump around it.
    /// </summary>
    [Fact]
    public void AConformantSubcomponentReportsNothing()
        => Assert.DoesNotContain(ValidateUnderDec("ISO"), r => r.RuleName == "Profile-CodeNotInValueSet");

    /// <summary>
    /// A constraint the profile states on a data type is reported against the element it reached, quoting the
    /// publisher's own description.
    /// </summary>
    /// <remarks>
    /// The element label is what tells a reader <em>which</em> value broke a constraint that every <c>DTM</c> in
    /// the message shares; the description is quoted verbatim, <c>'xxx'</c> and all, because it is the
    /// profile's claim rather than ours.
    /// </remarks>
    [Fact]
    public void ADatatypeConstraintFindingNamesTheElementAndQuotesTheProfile()
    {
        string message = OruWithAssigningAuthority.Replace("{0}", "ISO", StringComparison.Ordinal)
            + "||||||||NOTADATE"; // OBX-7 .. OBX-13 empty, then OBX-14, the observation's DTM

        ValidationResult v = Assert.Single(
            new Hl7Validator(Dec).Validate(new Hl7Parser().Parse(message, 0)),
            r => r.RuleName == ValidationRules.ProfileConstraintViolated);

        Assert.Equal(14, v.FieldIndex);
        Assert.Equal(
            "OBX.14: Element 'xxx' SHALL follow the Date/Time pattern 'YYYY[MM[DD[HH[MM[SS[.S[S[S[S]]]]]]]]][+/-ZZZZ]'.",
            v.Detail);
    }

    /// <summary>
    /// A malformed message timestamp is reported once, by the rule that owns it, even where the profile states a
    /// format constraint on the same value.
    /// </summary>
    /// <remarks>
    /// DEC states a date/time pattern on MSH-7's <c>DTM</c>, and <c>TS-DataType</c> judges the stronger claim —
    /// that the value is a real instant. The descent does not decide to stand down itself: the validator tells
    /// it which formats are judged elsewhere, so this fails if that decision is dropped on the way in, at any
    /// depth the walk reaches.
    /// </remarks>
    [Fact]
    public void AMalformedMessageTimestampIsReportedOnceByTheRuleThatOwnsIt()
    {
        string message = OruWithAssigningAuthority
            .Replace("{0}", "ISO", StringComparison.Ordinal)
            .Replace("20240101120000||ORU", "NOTADATE||ORU", StringComparison.Ordinal);

        ValidationResult v = Assert.Single(
            new Hl7Validator(Dec).Validate(new Hl7Parser().Parse(message, 0)),
            r => r.Segment == Hl7Segments.Msh && r.FieldIndex == 7);

        Assert.Equal(ValidationRules.TsDataType, v.RuleName);
    }

    #endregion
}
