using SynapticLens.Conformance.Tests.Common;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Conformance.Tests;

/// <summary>
/// IHE PCD Alert Communication Management: the alert transactions and their result-status rules.
/// </summary>
public class ValidationAcmConformanceTests : ValidationConformanceBase
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Theory]
    [InlineData("ORU^R40^ORU_R40", true)] // [PCD-04] Report Alert
    [InlineData("ORA^R41^ORA_R41", true)] // [PCD-05] Report Alert Status
    [InlineData("ORU^R01^ORU_R01", false)] // DEC's message — a different profile's transaction
    [InlineData("ADT^A01^ADT_A01", false)]
    [Requirement(ConformanceRequirements.ValidationAcmMessageTypes)]
    public void AcmAcceptsEitherOfItsTransactionsAndNothingElse(string msgType, bool accepted)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(Acm, AlertMessage(msgType, "OBR|1"));

        Assert.Equal(accepted, !results.Any(r => r.RuleName == "MSH-FieldValue" && r.FieldIndex == 9));
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationAcmAlertResultStatus)]
    public void AlertResultStatusIsPinnedInAReportAlertButNotInAStatusReport()
    {
        // OBX-11 = 'P' (preliminary). The same profile, the same field, the same value — and the verdict turns on
        // *which transaction* the message is. A profile-wide rule would flag both.
        const string Preliminary = "OBX|1|NM|150456^MDC_PULS_OXIM_SAT_O2^MDC|1.0.0.1|98||||||P";

        ValidationResult v = Assert.Single(
            ValidateAs(Acm, AlertMessage("ORU^R40^ORU_R40", "OBR|1", Preliminary)),
            r => r.RuleName == "OBX-AlertResultStatus");
        Assert.Equal(11, v.FieldIndex);
        Assert.Equal(Severity.Error, v.Severity);

        Assert.DoesNotContain(
            ValidateAs(Acm, AlertMessage("ORA^R41^ORA_R41", "OBR|1", Preliminary)),
            r => r.RuleName == "OBX-AlertResultStatus");

        // And the value the framework does allow is clean.
        Assert.DoesNotContain(
            ValidateAs(Acm, AlertMessage("ORU^R40^ORU_R40", "OBR|1",
                "OBX|1|NM|150456^MDC_PULS_OXIM_SAT_O2^MDC|1.0.0.1|98||||||F")),
            r => r.RuleName == "OBX-AlertResultStatus");
    }

    [Theory]
    // App B.8.3 says receivers recognise a device row by the *trailing* zeros in OBX-4, so the test is the last
    // position rather than the metric one. These two paths both have a zero metric and differ only in what
    // follows it, which is what makes them the discriminating pair:
    [InlineData("1.1.0.0", false)] // terminates at the VMD — a containment row, carrying no result
    [InlineData("1.1.0.0.1", true)] // names a facet of it — an observation, so its result status is constrained
    [Requirement(ConformanceRequirements.ValidationAcmAlertResultStatus)]
    public void OnlyRowsThatTerminateInAZeroAreTreatedAsDescribingTheDevice(string subId, bool expectFinding)
    {
        // The publisher's own reference alert carries both shapes and values them differently — 'X' on the
        // containment rows, 'F' on every row carrying an alert value — which is the evidence for reading
        // "trailing zeros" as the end of the path.
        IReadOnlyList<ValidationResult> results = ValidateAs(Acm, AlertMessage("ORU^R40^ORU_R40", "OBR|1",
            $"OBX|1|ST|68482^MDC_ATTR_ALARM_STATE^MDC|{subId}|active||||||X"));

        Assert.Equal(expectFinding, results.Any(r => r.RuleName == "OBX-AlertResultStatus"));
    }

    [Theory]
    // Every code HL7 Table 0155 defines. In [PCD-04] the framework pins none of them: the value *is* the alert
    // recipient's answer to "do you want [PCD-05] back", so NE and not-NE are both conformant statements.
    [InlineData("NE")]
    [InlineData("AL")]
    [InlineData("ER")]
    [InlineData("SU")]
    [Requirement(ConformanceRequirements.ValidationAcmApplicationAcknowledgement)]
    public void AnApplicationAcknowledgementTypeIsUnpinnedInAReportAlert(string ackType)
    {
        // The publisher's own reference alert validates with zero findings, so anything reported here is the
        // substitution's doing and nothing else.
        IReadOnlyList<ValidationResult> results =
            ValidateAs(Acm, NistReferenceAlert.Replace("|AL|NE|", $"|AL|{ackType}|", StringComparison.Ordinal));

        Assert.DoesNotContain(results, r => r.Segment == Hl7Segments.Msh && r.FieldIndex == 16);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationAcmApplicationAcknowledgement)]
    public void AnApplicationAcknowledgementTypeIsStillPinnedInAReportAlertStatus()
    {
        // The sibling transaction [PCD-05], which App B.1 does pin. Same profile, same field — the verdict turns
        // on which transaction the message is, exactly as the result-status rule above does.
        const string ReportAlertStatus =
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORA^R41^ORA_R41|MSG1|P|2.6|||AL|AL\rMSA|AA|MSG1";

        ValidationResult v = Assert.Single(
            ValidateAs(Acm, ReportAlertStatus),
            r => r.Segment == Hl7Segments.Msh && r.FieldIndex == 16);

        Assert.Equal("MSH-FieldValue", v.RuleName);
        Assert.Equal(Severity.Error, v.Severity);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationAcmApplicationAcknowledgement)]
    public void AnApplicationAcknowledgementTypeOutsideTheCodeTableIsStillReported()
    {
        // The discriminating half. Unpinning MSH-16 must hand the field to the published profile's own HL70155
        // binding, not switch checking off — a pin suppresses the value set covering the same field, so removing
        // one without the other would silently accept anything at all here.
        ValidationResult v = Assert.Single(
            ValidateAs(Acm, NistReferenceAlert.Replace("|AL|NE|", "|AL|XX|", StringComparison.Ordinal)),
            r => r.Segment == Hl7Segments.Msh && r.FieldIndex == 16);

        Assert.Equal("Profile-CodeNotInValueSet", v.RuleName);
        Assert.Contains("HL70155", v.Detail, StringComparison.Ordinal);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationAcmApplicationAcknowledgement)]
    public void TheAcceptAcknowledgementTypeIsStillCheckedInAReportAlert()
    {
        // App B.1 names [PCD-04] in MSH-15's list and not in MSH-16's, so loosening the second must leave the
        // first answered. Which layer answers is worth stating rather than leaving open: the published profile
        // pins MSH-15 for this message type, so it speaks and the framework-sourced pin stands down. This test
        // therefore pins the *outcome*, not the framework rule — planting the framework pin away leaves it green,
        // and ValidationDecConformanceTests covers that rule over the transaction no profile export exists for.
        IReadOnlyList<ValidationResult> results =
            ValidateAs(Acm, NistReferenceAlert.Replace("|AL|NE|", "|NE|NE|", StringComparison.Ordinal));

        ValidationResult v = Assert.Single(results, r => r.Segment == Hl7Segments.Msh && r.FieldIndex == 15);
        Assert.Equal("Profile-ConstraintViolated", v.RuleName);
        Assert.Equal(Severity.Error, v.Severity);
        Assert.DoesNotContain(results, r => r.RuleName == "MSH-FieldValue");
    }

    #endregion
}
