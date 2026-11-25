using SynapticLens.Conformance.Tests.Common;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Conformance.Tests;

/// <summary>
/// IHE PCD-01 Device Enterprise Communication: message type, the common layer it pulls in, its
/// acknowledgement values, and the segments it does not support.
/// </summary>
public class ValidationDecConformanceTests : ValidationConformanceBase
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    [Requirement(ConformanceRequirements.ValidationDecAcknowledgementValues)]
    public void TheProfilesOwnConstraintSupersedesTheFrameworkSourcedPin()
    {
        // Both the Technical Framework text and the published profile pin MSH-15 to AL. The profile is the
        // authority where one covers the message, so the defect is reported once and as the profile's own claim.
        IReadOnlyList<ValidationResult> results =
            ValidateAs(Dec, DecOru.Replace("|AL|NE", "|NE|NE", StringComparison.Ordinal));

        ValidationResult v = Assert.Single(results, r => r.Segment == Hl7Segments.Msh && r.FieldIndex == 15);
        Assert.Equal("Profile-ConstraintViolated", v.RuleName);
        Assert.DoesNotContain(results, r => r.RuleName == "MSH-FieldValue");
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationDecAcknowledgementValues)]
    public void TheFrameworkSourcedPinStillReportsWhereNoProfileCoversTheMessage()
    {
        // Report Alert Status is a transaction the alert profile defines but NIST publishes no profile export
        // for, so nothing stands down and the framework-sourced rule remains the only thing enforcing MSH-15.
        const string ReportAlertStatus =
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORA^R41^ORA_R41|MSG1|P|2.6|||NE|NE\rMSA|AA|MSG1";

        ValidationResult v = Assert.Single(
            ValidateAs(Acm, ReportAlertStatus),
            r => r.RuleName == "MSH-FieldValue" && r.FieldIndex == 15);

        Assert.Equal(Severity.Error, v.Severity);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationDecAppliesThePcdCommonLayer)]
    public void AcmAloneAlsoEnforcesThePcdCommonConstraints()
    {
        // The same inheritance DEC has: ACM's MSH usage *is* Appendix B.1, so ticking ACM alone must bring it.
        // Asserted on the field rather than the rule id, exactly as the DEC case is: ACM now has a published
        // profile too, so the constraint is carried by that rather than by the hand-sourced common layer. What
        // must not change is that MSH-8 is still rejected.
        ValidationResult v = Assert.Single(
            ValidateAs(Acm,
                "MSH|^~\\&|App|Fac|R|RF|20240101120000|SEC|ORU^R40^ORU_R40|MSG1|P|2.6|||AL|NE\rPID|1||X\rOBR|1"),
            r => r.Segment == Hl7Segments.Msh && r.FieldIndex == 8);
        Assert.Equal(Severity.Error, v.Severity);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationDecMessageType)]
    public void DecRequiresTheFullyQualifiedMessageType()
    {
        // The baseline is clean, so the only thing this test changes is MSH-9 losing its structure component.
        Assert.DoesNotContain(ValidateAs(Dec, DecOru), r => r.RuleName == "MSH-FieldValue");

        ValidationResult v = Assert.Single(
            ValidateAs(Dec, DecOru.Replace("ORU^R01^ORU_R01", "ORU^R01", StringComparison.Ordinal)),
            r => r.RuleName == "MSH-FieldValue");
        Assert.Equal(9, v.FieldIndex);
        Assert.Equal(Severity.Error, v.Severity);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationDecMessageType)]
    public void AProfilePinningMsh9AnswersForItsStructureComponentAlone()
    {
        // Two rules can see a wrong structure code, and one defect must not read as two findings. The profile's
        // pin is the stronger statement — it names the whole of MSH-9 — so the base structure check stands down
        // wherever a profile pins the field, the same precedence the value-set bindings already take.
        IReadOnlyList<ValidationResult> results =
            ValidateAs(Dec, DecOru.Replace("ORU^R01^ORU_R01", "ORU^R01^ORU_R99", StringComparison.Ordinal));

        Assert.Single(results, r => r.RuleName == "MSH-FieldValue" && r.FieldIndex == 9);
        Assert.DoesNotContain(results, r => r.RuleName == "MSH-MessageStructure");
    }

    [Theory]
    [InlineData("|AL|NE", "|NE|NE", 15)] // accept ack type must be AL
    [InlineData("|AL|NE", "|AL|AL", 16)] // application ack type must be NE
    [Requirement(ConformanceRequirements.ValidationDecAcknowledgementValues)]
    public void DecPinsTheAcknowledgementValues(string correct, string wrong, int field)
    {
        // Asserted on the *field* rather than a rule id, for the same reason the unsupported-segment test below
        // is: the guarantee now holds via the published profile where one covers the message — which states these
        // values itself — and via the framework text where none does. Which of the two reported it is settled by
        // TheProfilesOwnConstraintSupersedesTheFrameworkSourcedPin, so it is not restated here.
        Assert.DoesNotContain(ValidateAs(Dec, DecOru), r => r.Segment == Hl7Segments.Msh && r.FieldIndex == field);

        ValidationResult v = Assert.Single(
            ValidateAs(Dec, DecOru.Replace(correct, wrong, StringComparison.Ordinal)),
            r => r.Segment == Hl7Segments.Msh && r.FieldIndex == field);

        Assert.Equal(Severity.Error, v.Severity);
    }

    [Theory]
    [InlineData("SFT|Vendor")]
    [InlineData("PD1|A")]
    [Requirement(ConformanceRequirements.ValidationDecUnsupportedSegments)]
    public void DecRejectsSegmentsTheTransactionDoesNotSupport(string segment)
    {
        // Same message, one extra segment — so the segment is unambiguously what the rule fired on. Asserted on
        // the *segment* rather than a rule id, because the guarantee now holds via the published profile where
        // one covers the message and via the framework text where none does.
        //
        // The structural diagnostic is excluded because appending the segment makes the message unplaceable as
        // well as unsupported: both are true of it, and only the second is this requirement's subject. That the
        // resolution warning also appears is asserted where it belongs, in the profile suite.
        bool IsRejection(ValidationResult r)
            => r.Segment == segment[..3] && r.RuleName != ValidationRules.ProfileStructureUnresolved;

        Assert.DoesNotContain(ValidateAs(Dec, DecOru), IsRejection);

        ValidationResult v = Assert.Single(ValidateAs(Dec, DecOru + "\r" + segment), IsRejection);
        Assert.Equal(Severity.Error, v.Severity);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationDecUnsupportedSegments)]
    public void TheFrameworkTextRejectsUnsupportedSegmentsWhereNoProfileCoversTheMessage()
    {
        // The other half of the requirement, which the test above cannot reach: its message is one DEC's published
        // profile covers, so the profile reports the segment and the framework-sourced rule stands down. A type the
        // profile does not cover leaves the framework text as the only thing that can say SFT is unsupported.
        const string UncoveredCarryingSoftware =
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01^ADT_A01|MSG1|P|2.6|||AL|NE\r"
            + "SFT|Vendor\rEVN|A01|20240101120000\rPID|1||X";

        ValidationResult v = Assert.Single(
            ValidateAs(Dec, UncoveredCarryingSoftware), r => r.RuleName == "Segment-NotSupported");
        Assert.Equal("SFT", v.Segment);
        Assert.Equal(Severity.Error, v.Severity);

        // And it is DEC's statement rather than Appendix B's: the common layer alone does not reject SFT.
        Assert.DoesNotContain(
            ValidateAs(PcdCommon, UncoveredCarryingSoftware), r => r.RuleName == "Segment-NotSupported");
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationDecAppliesThePcdCommonLayer)]
    public void DecAloneStillEnforcesThePcdCommonConstraints()
    {
        // DEC is defined over Appendix B's common segment usage, so ticking DEC on its own must not validate less
        // than ticking the common layer would. MSH-8 is not supported under PCD — a rule DEC never restates.
        const string WithSecurity = "MSH|^~\\&|App|Fac|R|RF|20240101120000|SEC|ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
            + "PID|1||X\rOBR|1\rOBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC||120";

        // Asserted on the field rather than the rule id: the common layer's constraint is now carried by the
        // published profile for DEC messages, so what matters is that MSH-8 is still rejected.
        ValidationResult v = Assert.Single(
            ValidateAs(Dec, WithSecurity),
            r => r.Segment == Hl7Segments.Msh && r.FieldIndex == 8);
        Assert.Equal(Severity.Error, v.Severity);
    }

    #endregion
}
