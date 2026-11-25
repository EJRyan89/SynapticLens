using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// Where the code rules deliberately say nothing once they can reach a component.
/// </summary>
/// <remarks>
/// These are <em>our</em> decisions rather than HL7 mandates, which is why they are here and not in the
/// conformance suite: the standard states what a table permits, while judging that nothing else in the build
/// already owns the field — and that one table is a registry rather than a closed set — is engineering
/// judgement. Each one exists because widening the rule to component depth reported a message that is
/// conformant, so a silent regression here means shipping a false positive.
/// </remarks>
public class CodedComponentStandDownTests
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Every <c>Field-Code</c> finding one message earns against the stated target.
    /// </summary>
    private IReadOnlyList<ValidationResult> CodeFindings(Hl7Version version, string message)
        => [.. new Hl7Validator(new Hl7Standard(version, []))
            .Validate(_parser.Parse(message))
            .Where(r => r.RuleName == "Field-Code")];

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// Table 0396 is an open registry, so a coding system it does not list is not reported.
    /// </summary>
    /// <remarks>
    /// The table ships <c>99zzz</c>, <c>L</c>, <c>HL7nnnn</c> and <c>ISOnnnn</c> for systems it does not
    /// enumerate, which is a table saying it is not exhaustive. Every value below is one a real message
    /// carries and none is in the table: <c>EUI-64</c> and <c>ISO639</c> come from the publishers' own
    /// reference messages, and <c>MDC</c> — which IHE PCD mandates — was only added to the table in v2.6, so
    /// enforcing it would report every conformant PCD message read against v2.5.1.
    /// </remarks>
    [Theory]
    [InlineData("EUI-64")]
    [InlineData("ISO639")]
    [InlineData("MDC")]
    public void ACodingSystemOutsideTable0396IsNotReported(string codingSystem)
        => Assert.Empty(CodeFindings(
            Hl7Version.V251,
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.5.1\rPID|1||X\rOBR|1\r"
                + $"OBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^{codingSystem}||9"));

    /// <summary>
    /// <c>MSH-9</c>'s components are owned by other rules, so the code rule stays silent on them.
    /// </summary>
    /// <remarks>
    /// <c>MSH-9.3</c> is <c>MSH-MessageStructure</c>'s subject, answered from <c>Hl7MessageStructures</c>, which
    /// is deliberately narrower than Table 0354 and returns <em>not claimed</em> where nobody sourced a
    /// structure. <c>MSH-9.2</c>'s vocabulary is extended by every profile defining a trigger event of its own.
    /// The four values below are carried by the publishers' own reference messages and none is in Table 0003.
    /// </remarks>
    [Theory]
    [InlineData("ORU^R40^ORU_R40")]
    [InlineData("ORU^R45^ORU_R45")]
    [InlineData("QSB^Z66^QSB_Q16")]
    public void TheComponentsOfMessageTypeAreNotJudgedAgainstTheirTables(string msgType)
        => Assert.DoesNotContain(
            CodeFindings(
                Hl7Version.V26,
                $"MSH|^~\\&|App|Fac|R|RF|20240101120000||{msgType}|MSG1|P|2.6\rPID|1||X\rOBR|1"),
            r => r.Segment == "MSH" && r.FieldIndex == 9);

    /// <summary>
    /// The alternate identifier is paired with its own coding system, so the field's table does not bind it.
    /// </summary>
    /// <remarks>
    /// <c>CWE.4</c> is by definition drawn from a <em>different</em> vocabulary than <c>CWE.1</c> — that is what
    /// makes it alternate — and <c>CWE.6</c> names which. Judging it against the field's table would report a
    /// sender doing exactly what the composite is for. <c>ORC-29</c> is bound to Table 0482, whose values are
    /// <c>I</c> and <c>O</c>; the alternate below is in neither.
    /// </remarks>
    [Fact]
    public void TheAlternateIdentifierIsNotJudgedAgainstTheFieldsTable()
        => Assert.DoesNotContain(
            CodeFindings(
                Hl7Version.V26,
                "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6\rPID|1||X\rOBR|1\r"
                    + "ORC|NW||||||||||||||||||||||||||||I^Inpatient^HL70482^ZZ^Something^99LOCAL"),
            r => r.Segment == "ORC" && r.FieldIndex == 29);

    /// <summary>
    /// The <c>OBX-5</c> walk asks about form, never vocabulary.
    /// </summary>
    /// <remarks>
    /// It is the one walk that still runs under an applied profile, and under a profile a coded value belongs to
    /// <c>Profile-CodeNotInValueSet</c>, which holds the extended set. Asking it about the base tables reports
    /// the publishers' own observations, whose coding system is <c>EUI-64</c>.
    /// </remarks>
    [Fact]
    public void TheObservationValueWalkDoesNotJudgeVocabulary()
        => Assert.Empty(CodeFindings(
            Hl7Version.V26,
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6\rPID|1||X\rOBR|1\r"
                + "OBX|1|CWE|150036^MDC_PRESS_BLD_ART_ABP^MDC||ZZZ^Something^EUI-64"));

    #endregion
}
