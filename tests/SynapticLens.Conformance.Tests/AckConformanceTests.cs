using System.Text;
using SynapticLens.Conformance.Tests.Common;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Conformance.Tests;

/// <summary>
/// §4 — Acknowledgement semantics, both directions: reading an inbound ACK (§4.1) and building one for a
/// received message (§4.2). Wire codes are written as literals throughout; the codes are HL7's, not ours.
/// </summary>
public class AckConformanceTests
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();

    private static readonly Hl7Standard PcdCommonStandard =
        new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdCommon)]);

    private const string InboundAdt =
        "MSH|^~\\&|SendApp|SendFac|RecvApp|RecvFac|20240101120000||ADT^A01|MSG00001|P|2.5\r"
        + "EVN|A01|20240101120000\r"
        + "PID|1||12345^^^MRN||Doe^John\r"
        + "PV1|1|I|WARD^101^A";

    #endregion

    #region Non-Public Properties/Methods

    private static AckCode ParseAck(string msa1)
        => AckParser.Parse(Encoding.UTF8.GetBytes($"MSH|^~\\&|R|F|S|SF|20240101||ACK|1|P|2.5\rMSA|{msa1}|MSG001\r"));

    // A PCD-01 observation report: MSH-15 AL asks for an accept acknowledgement, MSH-16 NE declines an
    // application one, which is what makes the answer a *commit* acknowledgement rather than an application one.
    private const string InboundPcdOru =
        "MSH|^~\\&|SendApp|SendFac|RecvApp|RecvFac|20240101120000||ORU^R01^ORU_R01|MSG00002|P|2.6|||AL|NE\r"
        + "PID|||X\r"
        + "OBR|1\r"
        + "OBX|1|NM|150456^MDC_PULS_OXIM_SAT_O2^MDC|1.0.0.1|98";

    private ParsedMessage BuildAck(AckCode code)
        => BuildAckFor(InboundAdt, code);

    private ParsedMessage BuildAckFor(string inbound, AckCode code)
    {
        byte[] bytes = AckBuilder.Build(_parser.Parse(inbound), code);
        return _parser.Parse(Encoding.UTF8.GetString(bytes).Trim('\r'));
    }

    // A minimal message whose MSH-15 (accept) and MSH-16 (application) acknowledgement-type fields are set to the
    // given literals; anything after MSH-14 is written verbatim so absent trailing fields can be expressed.
    private static ParsedMessage InboundWithAckTypes(string trailing)
        => new Hl7Parser().Parse(
            "MSH|^~\\&|SendApp|SendFac|RecvApp|RecvFac|20240101120000||ADT^A01|MSG1|P|2.6|||" + trailing + "\r"
            + "EVN|A01|20240101120000\rPID|1||X\rPV1|1|I");

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Theory]
    [InlineData("AA", AckCode.AA)]
    [InlineData("AE", AckCode.AE)]
    [InlineData("AR", AckCode.AR)]
    [Requirement(ConformanceRequirements.AckParsesOriginalModeCodes)]
    public void OriginalModeCodesAreReadAsTheirOutcome(string msa1, AckCode expected)
        => Assert.Equal(expected, ParseAck(msa1));

    [Theory]
    [InlineData("CA", AckCode.AA)]
    [InlineData("CE", AckCode.AE)]
    [InlineData("CR", AckCode.AR)]
    [Requirement(ConformanceRequirements.AckParsesEnhancedModeAliases)]
    public void EnhancedModeAliasesMapToTheSameOutcome(string msa1, AckCode expected)
        => Assert.Equal(expected, ParseAck(msa1));

    [Fact]
    [Requirement(ConformanceRequirements.AckUnparseableIsNoAck)]
    public void AnAbsentOrUnreadableAcknowledgementIsNeverReadAsSuccess()
    {
        Assert.Equal(AckCode.NoAck, AckParser.Parse(null));
        Assert.Equal(AckCode.NoAck, AckParser.Parse([]));
        Assert.Equal(AckCode.NoAck, AckParser.Parse(Encoding.UTF8.GetBytes(" \r\n ")));
        Assert.Equal(AckCode.NoAck, AckParser.Parse(Encoding.UTF8.GetBytes("not an hl7 message")));
        Assert.Equal(AckCode.NoAck, ParseAck("ZZ")); // unrecognized code
        Assert.Equal(AckCode.NoAck, AckParser.Parse(
            Encoding.UTF8.GetBytes("MSH|^~\\&|R|F|S|SF|20240101||ACK|1|P|2.5\rMSA\r"))); // MSA with no code
    }

    [Fact]
    [Requirement(ConformanceRequirements.AckRequiresMsa)]
    public void AnAcknowledgementWithoutAnMsaSegmentFailsValidation()
    {
        // "MSA" as an independent literal rather than Hl7Segments.Msa: the expectation is HL7's, and reading the
        // constant under test on both sides would pass whatever the constant became.
        ParsedMessage noMsa = _parser.Parse(
            "MSH|^~\\&|R|F|S|SF|20240101120000||ACK|ACK00001|P|2.5");

        IReadOnlyList<ValidationResult> results = new Hl7Validator(new Hl7Standard(Hl7Version.V251, [])).Validate(noMsa);

        Assert.Contains(results, r => r.Severity == Severity.Error && r.Detail.Contains("MSA", StringComparison.Ordinal));
    }

    [Fact]
    [Requirement(ConformanceRequirements.AckCorrelatesToTheMessageSent)]
    public void AnAcknowledgementNamingADifferentControlIdIsReported()
    {
        ParsedMessage answeringSomethingElse = _parser.Parse(
            "MSH|^~\\&|R|F|S|SF|20240101120000||ACK|ACK00001|P|2.5\rMSA|AA|SOMEONE-ELSE");
        ParsedMessage answeringUs = _parser.Parse(
            "MSH|^~\\&|R|F|S|SF|20240101120000||ACK|ACK00001|P|2.5\rMSA|AA|MSG00001");

        // "MSG00001" is what the sender put in MSH-10; an acknowledgement that names anything else has answered
        // a different message, which no single-message validation can notice.
        Assert.Contains(
            AckInspector.Correlate(answeringSomethingElse, "MSG00001"),
            r => r.Severity == Severity.Error);
        Assert.Empty(AckInspector.Correlate(answeringUs, "MSG00001"));
    }

    [Fact]
    [Requirement(ConformanceRequirements.AckBuildEchoesControlId)]
    public void AGeneratedAcknowledgementEchoesTheInboundControlId()
    {
        ParsedMessage ack = BuildAck(AckCode.AA);

        Assert.Equal("MSG00001", ack.Segment("MSA")![2]); // the inbound MSH-10
    }

    [Fact]
    [Requirement(ConformanceRequirements.AckBuildSwapsRouting)]
    public void AGeneratedAcknowledgementIsAddressedBackToTheSender()
    {
        // Inbound: SendApp/SendFac -> RecvApp/RecvFac. The ACK must travel the other way.
        string[] msh = BuildAck(AckCode.AA).Segment("MSH")!;

        Assert.Equal("RecvApp", msh[3]); // the receiver becomes the sender
        Assert.Equal("RecvFac", msh[4]);
        Assert.Equal("SendApp", msh[5]); // and the original sender becomes the receiver
        Assert.Equal("SendFac", msh[6]);
    }

    [Theory]
    [InlineData(AckCode.AA, "AA")]
    [InlineData(AckCode.AE, "AE")]
    [InlineData(AckCode.AR, "AR")]
    [Requirement(ConformanceRequirements.AckBuildReflectsValidationOutcome)]
    public void AGeneratedAcknowledgementCarriesTheOutcomeInMsa1(AckCode code, string expectedMsa1)
        => Assert.Equal(expectedMsa1, BuildAck(code).Segment("MSA")![1]);

    [Theory]
    // The sender asked for an accept acknowledgement, so the answer is a commit code, not an application one.
    [InlineData(AckCode.AA, "CA")]
    [InlineData(AckCode.AE, "CE")]
    [InlineData(AckCode.AR, "CR")]
    [Requirement(ConformanceRequirements.AckBuildUsesTheRequestedAcknowledgementClass)]
    public void AnAcceptAcknowledgementCarriesACommitCode(AckCode code, string expectedMsa1)
        => Assert.Equal(expectedMsa1, BuildAckFor(InboundPcdOru, code).Segment("MSA")![1]);

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileFieldUsage)]
    public void AnAcknowledgementWeGenerateSatisfiesTheProfileWeValidateAgainst()
    {
        // The loop this increment exists to close: what the receiver puts on the wire is checked against the
        // published profile, so the two halves of the exchange cannot drift apart unnoticed.
        ParsedMessage ack = BuildAckFor(InboundPcdOru, AckCode.AA);

        Assert.DoesNotContain(
            new Hl7Validator(PcdCommonStandard).Validate([ack]),
            r => r.RuleName.StartsWith("Profile-", StringComparison.Ordinal));
    }

    [Theory]
    // One acknowledgement structure answers every trigger, so the profile is published without naming one.
    [InlineData("ACK^R01^ACK")]
    [InlineData("ACK^R40^ACK")]
    [Requirement(ConformanceRequirements.ValidationProfileFieldUsage)]
    public void AnAcknowledgementOfAnyTriggerResolvesToTheSameProfile(string messageType)
        => Assert.Single(IheMessageProfiles.FindAll(IheProfileCatalogue.PcdCommon, messageType));

    [Theory]
    [InlineData("ORU^R01^ORU_R01")] // a real type, but not one pcd-common publishes a profile for
    [InlineData("ADT^A01^ADT_A01")]
    [Requirement(ConformanceRequirements.ValidationProfileFieldUsage)]
    public void TheWildcardDoesNotSwallowMessageTypesItDoesNotCover(string messageType)
        => Assert.Empty(IheMessageProfiles.FindAll(IheProfileCatalogue.PcdCommon, messageType));

    [Fact]
    [Requirement(ConformanceRequirements.AckBuildUsesTheRequestedAcknowledgementClass)]
    public void AnAcknowledgementNamesTheTriggerItAnswersAndDeclinesFurtherAcknowledgement()
    {
        string[] msh = BuildAckFor(InboundPcdOru, AckCode.AA).Segment("MSH")!;

        // MSH-9 is ACK^<trigger of the message being answered>^ACK — the shape the profile is published under
        // and the reference acknowledgement carries. MSH-15/16 decline: an acknowledgement is not itself acked.
        Assert.Equal("ACK^R01^ACK", msh[9]);
        Assert.Equal("NE", msh[15]);
        Assert.Equal("NE", msh[16]);
    }

    [Fact]
    [Requirement(ConformanceRequirements.AckBuildReflectsValidationOutcome)]
    public void AGeneratedAcknowledgementRoundTripsBackThroughTheParser()
    {
        // The bytes we put on the wire must be readable as the same outcome by a peer (and by us).
        byte[] bytes = AckBuilder.Build(_parser.Parse(InboundAdt), AckCode.AA);

        Assert.Equal(AckCode.AA, AckParser.Parse(bytes));
    }

    [Fact]
    [Requirement(ConformanceRequirements.AckCodesArePublished)]
    public void TheAcknowledgementWireCodesAreTheHl7MandatedValues()
    {
        // Literals, not the constants: asserting a constant against itself would pin nothing.
        Assert.Equal("AA", Hl7AckCodes.Accept);
        Assert.Equal("AE", Hl7AckCodes.Error);
        Assert.Equal("AR", Hl7AckCodes.Reject);
        Assert.Equal("CA", Hl7AckCodes.AcceptEnhanced);
        Assert.Equal("CE", Hl7AckCodes.ErrorEnhanced);
        Assert.Equal("CR", Hl7AckCodes.RejectEnhanced);
    }

    [Fact]
    [Requirement(ConformanceRequirements.AckConditionCodesArePublished)]
    public void TheAcknowledgementConditionWireCodesAreTheHl7MandatedValues()
    {
        // HL7 Table 0155 — literals, not the constants, so the assertion is an oracle rather than a tautology.
        Assert.Equal("AL", Hl7AckConditions.Always);
        Assert.Equal("NE", Hl7AckConditions.Never);
        Assert.Equal("ER", Hl7AckConditions.ErrorReject);
        Assert.Equal("SU", Hl7AckConditions.Successful);
    }

    [Theory]
    // Silent only when the sender wants neither: accept NE and application NE-or-absent.
    [InlineData("NE|NE", false)] // neither requested -> no acknowledgement
    [InlineData("NE", false)]    // accept NE, application field absent -> no acknowledgement
    [InlineData("NE|AL", true)]  // accept NE but an application acknowledgement is still wanted -> answer
    [InlineData("AL|NE", true)]  // an accept acknowledgement is wanted -> answer
    [InlineData("ER|NE", true)]  // conditional accept type still requests one -> answer
    [Requirement(ConformanceRequirements.AckSuppressedWhenNoneRequested)]
    public void TheReceiverAnswersUnlessNoAcknowledgementWasRequested(string trailing, bool expected)
        => Assert.Equal(expected, AckBuilder.ShouldAcknowledge(InboundWithAckTypes(trailing)));

    [Fact]
    [Requirement(ConformanceRequirements.AckSuppressedWhenNoneRequested)]
    public void OriginalModeAndUnreadableMessagesAreAlwaysAnswered()
    {
        // No MSH-15 at all is original acknowledgement mode, which always answers.
        Assert.True(AckBuilder.ShouldAcknowledge(new Hl7Parser().Parse(InboundAdt)));
        // A message with no MSH segment cannot express NE, so it is answered (e.g. a rejected, unparseable one).
        Assert.True(AckBuilder.ShouldAcknowledge(
            new ParsedMessage(0, "", new Dictionary<string, List<string[]>>(), "", DateTimeOffset.UtcNow, null, null, 0)));
    }

    #endregion
}
