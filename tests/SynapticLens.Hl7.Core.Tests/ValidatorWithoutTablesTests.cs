using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// The validator with an edition's HL7 tables absent: the rules that read them fall silent, and nothing else moves.
/// </summary>
/// <remarks>
/// Most of these rules fall silent on their own, since every lookup answers null. The segment-id rule cannot — it
/// needs the complete list, so with none it would report every standard segment as unknown — and asks whether the
/// edition is loaded first. The message below gives it standard segments to get wrong, and the OBX-5 rule a
/// composite value it must leave unjudged rather than read as a primitive.
/// </remarks>
public class ValidatorWithoutTablesTests
{
    #region Non-Public Data Members

    /// <summary>
    /// The rule ids the base-standard families emit — every one that reads an edition's tables.
    /// </summary>
    private static readonly string[] TableBackedRules =
    [
        "Component-Required", "Field-Code", "Field-DataType", "Field-Length", "Field-Repetition",
        "Field-RepetitionCount", "OBX-ComponentRequired", "OBX-ValueForm", "Segment-Unknown",
    ];

    /// <summary>
    /// A v2.6 message carrying three defects only the tables can see — MSH-10 over v2.6's 199 characters, a
    /// segment id no edition defines outside the Z range, and a repeated PID-8, which does not repeat — beside
    /// standard segments and a composite OBX-5.
    /// </summary>
    private static readonly string Message =
        $"MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|{new string('9', 200)}|P|2.6\r"
        + "PID|1||X||Doe^Jane||19700101|F~M\r"
        + "QQQ|1\r"
        + "OBR|1\r"
        + "OBX|1|CWE|150036^MDC_PRESS_BLD_ART_ABP^MDC||17^Seventeen^L";

    private readonly Hl7Parser _parser = new();

    #endregion

    #region Non-Public Properties/Methods

    private IReadOnlyList<string> RulesReported(Hl7Definitions tables)
        => [.. new Hl7Validator(new Hl7Standard(Hl7Version.V26, []), tables)
            .Validate(_parser.Parse(Message))
            .Select(r => r.RuleName)
            .Distinct()];

    #endregion

    #region Test Methods

    /// <summary>
    /// With the tables, the three defects are reported — so their absence below is the stand-down, not a message
    /// that never had anything to find.
    /// </summary>
    [Fact]
    public void WithTheTablesTheirDefectsAreReported()
    {
        IReadOnlyList<string> reported = RulesReported(Hl7Definitions.Default);

        Assert.Contains("Field-Length", reported);
        Assert.Contains("Segment-Unknown", reported);
        Assert.Contains("Field-Repetition", reported);
    }

    /// <summary>
    /// Without them, no rule that reads them reports anything — including the two that would otherwise misfire.
    /// </summary>
    [Fact]
    public void WithoutTheTablesEveryRuleThatReadsThemStandsDown()
        => Assert.Empty(RulesReported(Hl7Definitions.Empty).Intersect(TableBackedRules));

    /// <summary>
    /// An observation value whose OBX-2 names a primitive type is still judged, because that form check needs no
    /// table.
    /// </summary>
    /// <remarks>
    /// The tables only tell the OBX-5 rule which types are composites. Standing the whole rule down with them
    /// would lose a check on <c>NM</c>, <c>SI</c> and the date types that has nothing to do with them — and a
    /// silence the rule did not need to keep is a report made shorter for no reason.
    /// </remarks>
    [Fact]
    public void APrimitiveObservationValueIsStillJudgedWithoutTheTables()
    {
        ParsedMessage message = _parser.Parse(
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6\r"
            + "PID|1||X\rOBR|1\r"
            + "OBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC||not-a-number");

        ValidationResult finding = Assert.Single(
            new Hl7Validator(new Hl7Standard(Hl7Version.V26, []), Hl7Definitions.Empty).Validate(message),
            r => r.RuleName == "OBX-ValueForm");

        Assert.Equal(5, finding.FieldIndex);
    }

    /// <summary>
    /// The rules that never read the tables answer identically either way.
    /// </summary>
    /// <remarks>
    /// The stand-down is confined to the families that need the data. A message structure the hand-sourced map
    /// carries is still checked, and so is everything else outside those families.
    /// </remarks>
    [Fact]
    public void RulesThatDoNotReadTheTablesAnswerTheSameWithoutThem()
        => Assert.Equal(
            RulesReported(Hl7Definitions.Default).Except(TableBackedRules).Order(StringComparer.Ordinal),
            RulesReported(Hl7Definitions.Empty).Order(StringComparer.Ordinal));

    #endregion
}
