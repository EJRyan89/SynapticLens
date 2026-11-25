using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Core.Tests.Common;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// ACK construction/parsing behaviour beyond the conformance guarantees. The wire codes, the enhanced-mode
/// aliases, no-ack handling, control-id echo and routing swap are conformance and live in
/// <c>SynapticLens.Conformance.Tests.AckConformanceTests</c>; these cover our own implementation choices —
/// leniency, fallbacks, and generated-id shape.
/// </summary>
public class AckBuilderDetailTests
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();

    #endregion

    #region Non-Public Properties/Methods

    private ParsedMessage BuildAndReparse(ParsedMessage inbound, AckCode code)
        => _parser.Parse(System.Text.Encoding.UTF8.GetString(AckBuilder.Build(inbound, code)).Trim('\r'));

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void TheAcknowledgementWeEmitCarriesTheStructureTheMapHoldsForIt()
    {
        // Two statements of one fact — AckBuilder's ACK^<trigger>^ACK and Hl7MessageStructures' entry for ACK —
        // and the validator now compares a received message against the second. If they ever diverge, every
        // acknowledgement this app sends is reported as wrong by the app receiving it. Read out of the built
        // message rather than asserted as a literal, so this fails on a change to either side.
        ParsedMessage ack = BuildAndReparse(_parser.Parse(Fixtures.ValidAdt.Trim('\r')), AckCode.AA);
        string[] components = ack.Segment(Hl7Segments.Msh)![9].Split(ack.Encoding.Component);

        Assert.Equal(3, components.Length);
        Assert.Equal("ACK", components[2]); // the published value, as a literal — the two sides agreeing on a
        Assert.Equal("ACK", Hl7MessageStructures.MessageStructure(Hl7Definitions.Default, Hl7Version.V26, Hl7MessageTypes.Ack)); // wrong one is not enough
        // And it round-trips: the emitted MSH-9 is one the structure check accepts.
        Assert.DoesNotContain(
            new Hl7Validator(new Hl7Standard(Hl7Version.V251, [])).Validate(ack),
            r => r.RuleName == ValidationRules.MshMessageStructure);
    }

    [Fact]
    public void AckCodeIsMatchedCaseInsensitively() // MSA-1 is upper-cased before matching — our leniency
    {
        string ack = "MSH|^~\\&|R|F|S|SF|20240101||ACK|1|P|2.5\rMSA|aa|MSG001\r";
        Assert.Equal(AckCode.AA, AckParser.Parse(System.Text.Encoding.UTF8.GetBytes(ack)));
    }

    [Fact]
    public void BuildingWithNoAckEmitsAcceptRatherThanAnEmptyCode() // our choice, not an HL7 rule
    {
        ParsedMessage inbound = _parser.Parse(Fixtures.ValidAdt.Trim('\r'));
        Assert.Equal("AA", BuildAndReparse(inbound, AckCode.NoAck).Segment(Hl7Segments.Msa)![1]);
    }

    [Fact]
    public void BuildFallsBackToDefaultProcessingIdAndVersionForShortMsh()
    {
        // Inbound MSH stops at MSH-10 — no MSH-11 (processing id) or MSH-12 (version).
        ParsedMessage inbound =
            _parser.Parse("MSH|^~\\&|SendApp|SendFac|RecvApp|RecvFac|20240101120000||ADT^A01|CTRLID");
        string[] msh = BuildAndReparse(inbound, AckCode.AA).Segment(Hl7Segments.Msh)!;

        Assert.Equal("P", msh[11]); // processing id falls back to "P"
        // Version falls back to the configured default target. An inbound message that *does* state its version
        // is echoed instead (see BuildEchoesInboundProcessingIdAndVersionWhenPresent), so this fallback only
        // applies to an MSH too short to say.
        Assert.Equal("2.6", msh[12]);
        Assert.Equal(16, msh[10].Length); // generated ACK control id is 16 chars
    }

    [Fact]
    public void BuildEchoesInboundProcessingIdAndVersionWhenPresent()
    {
        ParsedMessage inbound = _parser.Parse(
            "MSH|^~\\&|SendApp|SendFac|RecvApp|RecvFac|20240101120000||ADT^A01|CTRLID|T|2.7");
        string[] msh = BuildAndReparse(inbound, AckCode.AA).Segment(Hl7Segments.Msh)!;

        Assert.Equal("T", msh[11]);
        Assert.Equal("2.7", msh[12]);
    }

    [Fact]
    public void ObservationContainmentRulesOnlyApplyWhenTheProfileIsAppliedAndTheSubIdIsPresent()
    {
        // A design choice rather than a standards mandate — which is why it lives here and not in the conformance
        // suite: the OBX containment rules are opt-in with the PCD profile, and OBX-4 is conditional even then.
        const string Report =
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\rPID|1||X\rOBR|1\r";

        // Nonsense sub-id, but no PCD profile applied — nothing to say about containment.
        Assert.DoesNotContain(
            new Hl7Validator(new Hl7Standard(Hl7Version.V26, []))
                .Validate(_parser.Parse(Report + "OBX|1|NM|8867-4^Heart rate^LN|nonsense|72")),
            r => r.RuleName.StartsWith("OBX-", StringComparison.Ordinal));

        // Profile applied, but the sub-id is absent, which Table B.8-1 permits (OBX-4 is conditional).
        Hl7Standard pcd = new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdCommon)]);
        Assert.DoesNotContain(
            new Hl7Validator(pcd).Validate(_parser.Parse(Report + "OBX|1|NM|8867-4^Heart rate^LN||72")),
            r => r.RuleName.StartsWith("OBX-", StringComparison.Ordinal));
    }

    #endregion
}
