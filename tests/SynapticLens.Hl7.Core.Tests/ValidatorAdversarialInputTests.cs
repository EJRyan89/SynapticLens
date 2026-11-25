using CsCheck;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// The validator answers for every message the parser can produce, under every target the picker can build: a
/// finding for what is wrong, never an exception.
/// </summary>
/// <remarks>
/// An exception from <c>Validate</c> is worse than a missing finding. The Receiver would reject the message it was
/// checking; the Simulator reviews every acknowledgement it reads back with it; and an import fails outright. The
/// inputs are damaged messages under any delimiter set, and damaged copies of the device messages this
/// application is mostly pointed at, so the PCD rules see content shaped like what they were written for.
/// </remarks>
public class ValidatorAdversarialInputTests
{
    #region Non-Public Data Members

    private static readonly string[] Corpus =
    [
        Common.Fixtures.ValidAdt,
        Common.Fixtures.InvalidAdt,
        Common.Fixtures.TwoDevices,
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE||||IHE_PCD_001^IHE PCD^1.3.6.1.4.1.19376.1.6.1.1.1^ISO\r"
            + "PID|1||X^^^H^PI||Doe^John\rPV1|1|I\rOBR|1|A^B|C^D|182777000^monitoring of patient^SNOMED-CT|||20240101120000\r"
            + "OBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC|1.1.1.1|120|266016^MDC_DIM_MMHG^MDC|||||R|||20240101120000\r"
            + "OBX|2|ST|68492^MDC_ATTR_ALERT_INDICATION^MDC|1.1.1.2|x||||||R\r"
            + "OBX|3|NA|69121^MDC_OBS_WAVE_CTS^MDC|1.1.1.3|1^2^3|266016^MDC_DIM_MMHG^MDC||||F\r",
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R40^ORU_R40|MSG1|P|2.6|||AL|NE\rPID|1||X\rOBR|1\r"
            + "OBX|1|ST|196670^MDC_EVT_LO^MDC|1.0.0.0.1|lo\r",
        "MSH|^~\\&|R|F|S|SF|20240101||ACK^R01^ACK|1|P|2.6|||NE|NE\rMSA|CA|MSG1\rERR||||E\r",
        "MSH|^~\\&|A|B|C|D|20240101||QBP^Q22^QBP_Q21|1|P|2.5\rQPD|IHE PDQ Query|Q1|@PID.5.1.1^Doe\rRCP|I|10^RD\r",
        "MSH|^~\\&|A|B|C|D|20240101||RGV^O15^RGV_O15|1|P|2.6\rPID|1||X\rORC|RE|1\rRXG|1||20240101|1^x^MDC|1|mL\r",
    ];

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Every target the picker can build: both versions, alone and under each catalogued profile, with every
    /// content module enabled wherever it applies.
    /// </summary>
    private static Hl7Standard[] Targets()
    {
        List<Hl7Standard> targets = [];
        foreach (Hl7Version version in Enum.GetValues<Hl7Version>())
        {
            targets.Add(new Hl7Standard(version, []));
            foreach (IheProfileInfo profile in IheProfileCatalogue.Known)
            {
                string[] modules =
                [
                    .. IheContentModuleCatalogue.Known
                        .Where(m => m.AppliesWithin.Contains(profile.Id, StringComparer.Ordinal))
                        .Select(m => m.Id),
                ];
                targets.Add(new Hl7Standard(version, [new AppliedProfile(profile.Id, ContentModules: modules)]));
            }
        }

        return [.. targets];
    }

    private static Gen<string> Messages
        => Gen.Frequency(
            (3, Hl7Gen.Mutate(Gen.OneOf(Corpus))),
            (2, Hl7Gen.Mutated),
            (1, Hl7Gen.WellFormed),
            (1, Gen.OneOf(Corpus)));

    private static string Visible(string text)
        => text.Replace("\r", "<CR>", StringComparison.Ordinal);

    private static string Describe((Hl7Standard Target, string Text) input)
        => $"{input.Target.Version} [{string.Join(", ", input.Target.Profiles.Select(p => p.ProfileId))}] "
            + Visible(input.Text);

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void ValidateAnswersAnyMessageUnderAnyTarget()
        => Fuzz.Check(
            Gen.Select(Gen.OneOf(Targets()), Messages),
            input => new Hl7Validator(input.Item1).Validate(new Hl7Parser().Parse(input.Item2)),
            Describe,
            cases: 1_500);

    [Fact]
    public void ValidateAnswersASetOfMessagesUnderTheDefaultTarget()
        => Fuzz.Check(
            Messages.Array[1, 5],
            texts => new Hl7Validator(Hl7Standard.Default)
                .Validate([.. texts.Select((t, i) => new Hl7Parser().Parse(t, i))]),
            texts => Visible(string.Join(" || ", texts)));

    [Fact]
    public void ValidateAnswersTheUnparseableStandIn()
    {
        // The Receiver and the Simulator both build this when the parser fails, and then validate it.
        ParsedMessage standIn = new(0, "garbage", new Dictionary<string, List<string[]>>(), string.Empty,
            DateTimeOffset.UtcNow, null, null, 7);

        foreach (Hl7Standard target in Targets())
        {
            Assert.NotEmpty(new Hl7Validator(target).Validate(standIn)); // "not a message" is itself a finding
        }
    }

    #endregion
}
