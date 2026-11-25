using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Generator.Tests;

/// <summary>
/// The PCD transactions whose profiles are imported, each generated in its own shape for its own target.
/// </summary>
/// <remarks>
/// Expectations are literals read from the sources — the imported profiles and the publishers' reference messages
/// under <c>standards/nist-pcd-profiles/</c> — never from the generator's own content map, so a value changed there
/// fails here rather than agreeing with itself.
/// </remarks>
public class GenerationPcdTransactionTests
{
    #region Non-Public Data Members

    private readonly Hl7MessageGenerator _generator = new();

    private static readonly Hl7Standard Dec = Target(IheProfileCatalogue.PcdDec);

    private static readonly Hl7Standard Idco = Target(IheProfileCatalogue.PcdIdco);

    private static readonly Hl7Standard Ipec = Target(IheProfileCatalogue.PcdIpec);

    private static readonly Hl7Standard Piv = Target(IheProfileCatalogue.PcdPiv);

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// A v2.6 target applying <paramref name="profileIds"/>, in that order.
    /// </summary>
    private static Hl7Standard Target(params string[] profileIds)
        => new(Hl7Version.V26, [.. profileIds.Select(id => new AppliedProfile(id))]);

    /// <summary>
    /// The one message <paramref name="msgType"/> generates for <paramref name="target"/>.
    /// </summary>
    private ParsedMessage One(Hl7Standard target, string msgType)
        => Assert.Single(_generator.Generate(new GenerationSpec { MsgType = msgType, Standard = target }).Messages);

    #endregion

    #region Public Interface

    /// <summary>
    /// Each transaction's target and the type it now offers.
    /// </summary>
    public static TheoryData<string, string> Transactions()
    {
        TheoryData<string, string> data = [];
        data.Add(IheProfileCatalogue.PcdIpec, "ORU^R42");
        data.Add(IheProfileCatalogue.PcdPiv, "RGV^O15");
        data.Add(IheProfileCatalogue.PcdIdco, "ORU^R01");
        return data;
    }

    #endregion

    #region Test Methods

    /// <summary>
    /// Each target offers its transaction, and nothing it did not before besides.
    /// </summary>
    [Fact]
    public void EachTargetOffersItsOwnTransaction()
    {
        Assert.Equal(["ORU^R42"], Hl7MessageStructures.GeneratableTypesFor(Ipec));
        Assert.Equal(["RGV^O15"], Hl7MessageStructures.GeneratableTypesFor(Piv));
        Assert.Equal(["ORU^R01"], Hl7MessageStructures.GeneratableTypesFor(Idco));
    }

    /// <summary>
    /// A generated message of each transaction validates with no finding at all under its own target.
    /// </summary>
    [Theory]
    [MemberData(nameof(Transactions))]
    public void EachTransactionValidatesCleanUnderItsOwnTarget(string profileId, string msgType)
    {
        Hl7Standard target = Target(profileId);

        Assert.Empty(new Hl7Validator(target).Validate(One(target, msgType)));
    }

    /// <summary>
    /// IDCO's message is IDCO's: its own profile identifier, an interrogation session for the order, and an
    /// implantable-device term for the observation — with no containment path, which IDCO's rows do not carry.
    /// </summary>
    [Fact]
    public void AnIdcoResultIsShapedForIdco()
    {
        ParsedMessage msg = One(Idco, "ORU^R01");

        Assert.Equal("IHE_PCD_009^IHE PCD^1.3.6.1.4.1.19376.1.6.1.9.1^ISO", msg.Field(Hl7Segments.Msh, 21));
        Assert.Equal("754051^MDC_IDC_ENUM_SESS_TYPE_Remote^MDC", msg.Field(Hl7Segments.Obr, 4));
        Assert.StartsWith("720", msg.Field(Hl7Segments.Obx, 3), StringComparison.Ordinal);
        Assert.Contains("^MDC_IDC_", msg.Field(Hl7Segments.Obx, 3), StringComparison.Ordinal);
        Assert.Equal(string.Empty, msg.Field(Hl7Segments.Obx, 4));
    }

    /// <summary>
    /// Modelling IDCO changes nothing about DEC's message.
    /// </summary>
    [Fact]
    public void ADecResultIsUnchanged()
    {
        ParsedMessage msg = One(Dec, "ORU^R01");

        Assert.Equal("IHE_PCD_001^IHE PCD^1.3.6.1.4.1.19376.1.6.4.1^ISO", msg.Field(Hl7Segments.Msh, 21));
        Assert.Equal("182777000^monitoring of patient^SCT", msg.Field(Hl7Segments.Obr, 4));
        Assert.Equal("149530^MDC_PULS_OXIM_PULS_RATE^MDC", msg.Field(Hl7Segments.Obx, 3));
        Assert.Equal("1.0.0.1", msg.Field(Hl7Segments.Obx, 4));
    }

    /// <summary>
    /// With DEC and IDCO both applied, the first listed shapes the message, names itself in MSH-21, and is the
    /// profile the validator then judges it by — so either order validates clean.
    /// </summary>
    [Theory]
    [InlineData(IheProfileCatalogue.PcdDec, IheProfileCatalogue.PcdIdco, "IHE_PCD_001")]
    [InlineData(IheProfileCatalogue.PcdIdco, IheProfileCatalogue.PcdDec, "IHE_PCD_009")]
    public void WithDecAndIdcoBothAppliedTheFirstShapesTheMessage(string first, string second, string entityId)
    {
        Hl7Standard target = Target(first, second);
        ParsedMessage msg = One(target, "ORU^R01");

        Assert.StartsWith(entityId + "^", msg.Field(Hl7Segments.Msh, 21), StringComparison.Ordinal);
        Assert.Empty(new Hl7Validator(target).Validate(msg));
    }

    /// <summary>
    /// PCIM still is not offered <c>ORU^R01</c>: its observation group requires two PRT per OBX, which nothing here
    /// generates, so neither DEC's nor IDCO's shape is one it admits.
    /// </summary>
    [Fact]
    public void APcimTargetIsStillNotOfferedAnObservationResult()
        => Assert.DoesNotContain("ORU^R01", Hl7MessageStructures.GeneratableTypesFor(Target(IheProfileCatalogue.PcdPcim)));

    /// <summary>
    /// An infusion pump event report says what happened: the event condition, delivery started.
    /// </summary>
    [Fact]
    public void AnInfusionPumpEventReportsItsEvent()
    {
        ParsedMessage msg = One(Ipec, "ORU^R42");

        Assert.Equal("ORU^R42^ORU_R01", msg.MsgType);
        Assert.Equal("68487^MDC_ATTR_EVT_COND^MDC", msg.Field(Hl7Segments.Obx, 3));
        Assert.Equal("197288^MDC_EVT_PUMP_DELIV_START^MDC", msg.Field(Hl7Segments.Obx, 5));
    }

    /// <summary>
    /// An infusion order carries its give and route, and asks for application acknowledgement as PIV requires —
    /// MSH-16 <c>AL</c>, where every other PCD transaction here says <c>NE</c>.
    /// </summary>
    [Fact]
    public void AnInfusionOrderCarriesItsGiveAndAsksToBeAcknowledged()
    {
        ParsedMessage msg = One(Piv, "RGV^O15");

        Assert.Equal("RGV^O15^RGV_O15", msg.MsgType);
        Assert.Equal(
            ["MSH", "PID", "ORC", "RXG", "RXR"],
            msg.OrderedSegments.Select(s => s.Id));
        Assert.Equal("AL", msg.Field(Hl7Segments.Msh, 15));
        Assert.Equal("AL", msg.Field(Hl7Segments.Msh, 16));
        Assert.Equal("RE", msg.Field(Hl7Segments.Orc, 1));
        Assert.Equal("3333^Heparin", msg.Field("RXG", 4));
        Assert.Equal("IHE_PCD_O15^IHE PCD^1.3.6.1.4.1.19376.1.6.1.3.1^ISO", msg.Field(Hl7Segments.Msh, 21));
    }

    /// <summary>
    /// The observations an interrogation or a pump event reports are added as instances and valued by path, and
    /// the message still validates — "an infusion pump event saying an infusion started at 50 mL/h" and "results
    /// from interrogating an implanted pacemaker", as plain-language requests the Generator can now express.
    /// </summary>
    [Fact]
    public void AnEventReportCarriesTheRateBesideTheEvent()
    {
        GenerationResult result = _generator.Generate(new GenerationSpec
        {
            MsgType = "ORU^R42",
            Standard = Ipec,
            Instances = [new SegmentInstances(Hl7Segments.Obx, 2)],
            Fields =
            [
                new("OBX[2].2", FieldValueMode.Uniform, ["NM"]),
                new("OBX[2].3", FieldValueMode.Uniform, ["157784^MDC_FLOW_FLUID_PUMP^MDC"]),
                new("OBX[2].5", FieldValueMode.Uniform, ["50"]),
                new("OBX[2].6", FieldValueMode.Uniform, ["265266^MDC_DIM_MILLI_L_PER_HR^MDC"]),
            ],
        });

        ParsedMessage msg = Assert.Single(result.Messages);
        Assert.Empty(result.Warnings);
        Assert.Equal("50", msg.Segments[Hl7Segments.Obx][1][5]);
        Assert.Empty(new Hl7Validator(Ipec).Validate(msg));
    }

    #endregion
}
