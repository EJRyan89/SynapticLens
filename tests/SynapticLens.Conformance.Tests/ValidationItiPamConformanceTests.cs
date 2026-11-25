using SynapticLens.Conformance.Tests.Common;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Conformance.Tests;

/// <summary>
/// IHE ITI PAM: which messages its two transactions admit, the usage their published profiles state, and how a
/// message type another applied profile also defines is judged.
/// </summary>
public class ValidationItiPamConformanceTests : ValidationConformanceBase
{
    #region Non-Public Data Members

    // The samples IHE publishes beside the profiles, verbatim, with explicit \r for the reason
    // ValidationItiPdqConformanceTests gives. Each is ASCII, which is why these two were chosen: several of their
    // siblings carry a Latin-1 byte a C# literal would have to re-encode.
    private const string PublishedCreatePatient =
        "MSH|^~\\&|OF_SMWAIDR2I|SMWAIDR2I|OTHER_CONVERGENCE|OTHER_CONVERGENCE|20070417121454||ADT^A28^ADT_A05|1323|P|2.5|||||FRA|8859/1|FR|\r"
        + "EVN||20070417121450||||20070417121450\r"
        + "PID|||SIR5533^^^SMOF^PI||JOHNCONVERGENCEWAID^Smith^^^^Monsi^L|||M|||||||||||0||||||1||||||\r"
        + "PV1||N|||||||||||||||||||||||||||||||||||||||||||||||||";

    private const string PublishedAdmit =
        "MSH|^~\\&|?|Saint-Louis|?|Saint-Louis|20050530082015||ADT^A01^ADT_A01|000001|T|2.5|||||FR|8859/15|EN\r"
        + "EVN||20050530082000|||1001^WHITE^Janine|20050530082000\r"
        + "PID|1||12345^^^Saint-Louis^PI||LAW^Robert^^^^^L|||M||||||||||987654^^^Saint-Louis^AN\r"
        + "ROL||AD|FHCP|7777^FAMILY^Bob\r"
        + "PV1|1|I|||||2001^BROWN^Charles";

    #endregion

    #region Non-Public Properties/Methods

    private static Hl7Standard PamIdentity { get; } =
        new(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.ItiPamIdentity)]);

    private static Hl7Standard PamEncounter { get; } =
        new(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.ItiPamEncounter)]);

    private static Hl7Standard Pix { get; } =
        new(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.ItiPix)]);

    private static Hl7Standard PixAndPamIdentity { get; } =
        new(Hl7Version.V251,
            [new AppliedProfile(IheProfileCatalogue.ItiPix), new AppliedProfile(IheProfileCatalogue.ItiPamIdentity)]);

    /// <summary>
    /// A message of the given type in the shape [ITI-30] states: EVN-1 left to MSH-9, a patient identifier
    /// qualified by its assigning authority, and the pseudo-PV1 carrying only the patient class "N".
    /// </summary>
    private static string Identity(string msgType, string evn = "EVN||20240101120000", string pv1 = "PV1||N")
        => $"MSH|^~\\&|App|Fac|Rcv|RcvFac|20240101120000||{msgType}|MSG1|P|2.5.1\r"
            + $"{evn}\r"
            + "PID|||MRN1^^^AUTH||Doe^Jane^^^^^L\r"
            + pv1;

    /// <summary>
    /// An encounter message of the given type: an admission, with the event-occurred time [ITI-31] requires.
    /// </summary>
    private static string Encounter(string msgType)
        => $"MSH|^~\\&|App|Fac|Rcv|RcvFac|20240101120000||{msgType}|MSG1|P|2.5.1\r"
            + "EVN||20240101120000||||20240101120000\r"
            + "PID|||MRN1^^^AUTH||Doe^Jane^^^^^L\r"
            + "PV1||I";

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Theory]
    [InlineData("ADT^A28^ADT_A05", true)] // create a patient
    [InlineData("ADT^A31^ADT_A05", true)] // update one
    [InlineData("ADT^A40^ADT_A39", true)] // the Merge option
    [InlineData("ADT^A47^ADT_A30", true)] // change an identifier
    [InlineData("ADT^A24^ADT_A24", true)] // the Link/Unlink option
    [InlineData("ADT^A37^ADT_A37", true)]
    [InlineData("ACK^A28^ACK", true)] // an acknowledgement of one
    [InlineData("ADT^A28", false)] // every [ITI-30] profile requires MSH-9.3
    [InlineData("ADT^A01^ADT_A01", false)] // an [ITI-31] admission — the other PAM transaction
    [InlineData("QBP^Q23^QBP_Q21", false)] // PIX's query
    [Requirement(ConformanceRequirements.ValidationItiPamIdentityMessageTypes)]
    public void PatientIdentityManagementAcceptsItsTriggersAndNothingElse(string msgType, bool accepted)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(PamIdentity, Identity(msgType));

        Assert.Equal(accepted, !results.Any(r => r.RuleName == "MSH-FieldValue" && r.FieldIndex == 9));
    }

    [Theory]
    [InlineData("ADT^A01^ADT_A01", true)] // the basic subset's admission
    [InlineData("ADT^A02^ADT_A02", true)] // Inpatient/Outpatient Encounter Management's transfer
    [InlineData("ADT^A14^ADT_A05", true)] // Pending Event Management's pending admit
    [InlineData("ADT^A44^ADT_A43", true)] // Advanced Encounter Management's account move
    [InlineData("ADT^A33^ADT_A21", true)] // Temporary Patient Transfers Tracking
    [InlineData("ADT^A40^ADT_A39", true)] // Maintain Demographics' merge
    [InlineData("ADT^Z99^ADT_A01", true)] // Historic Movement Management's update, IHE's own trigger
    [InlineData("ACK^A03^ACK", true)]
    [InlineData("ADT^A01", false)] // every [ITI-31] profile requires MSH-9.3
    [InlineData("ADT^A28^ADT_A05", false)] // an [ITI-30] create — the other PAM transaction
    [InlineData("ADT^Z40^ADT_A39", false)] // a static definition's label; its MSH-9 is ADT^A40^ADT_A39
    [Requirement(ConformanceRequirements.ValidationItiPamEncounterMessageTypes)]
    public void PatientEncounterManagementAcceptsItsTriggersAndNothingElse(string msgType, bool accepted)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(PamEncounter, Encounter(msgType));

        Assert.Equal(accepted, !results.Any(r => r.RuleName == "MSH-FieldValue" && r.FieldIndex == 9));
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationItiPamProfileUsage)]
    public void TheEventTypeCodeIsReportedWhereTheTriggerIsAlreadyInTheMessageType()
    {
        // [ITI-30] marks EVN-1 not supported: deprecated by HL7 2.5, with the trigger carried in MSH-9. The same
        // message with EVN-1 empty draws nothing, which says the rule reads the field rather than the segment.
        ValidationResult v = Assert.Single(
            ValidateAs(PamIdentity, Identity("ADT^A28^ADT_A05", evn: "EVN|A28|20240101120000")),
            r => r.Severity == Severity.Error);

        Assert.Equal("Profile-FieldNotSupported", v.RuleName);
        Assert.Equal("EVN", v.Segment);
        Assert.Equal(1, v.FieldIndex);
        Assert.Empty(ValidateAs(PamIdentity, Identity("ADT^A28^ADT_A05")));
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationItiPamProfileUsage)]
    public void APatientIdentifierWithoutItsAssigningAuthorityIsReported()
    {
        // [ITI-30] requires CX-1 and CX-4 of every PID-3 identifier: an id alone does not say whose it is, and
        // telling identities apart is the transaction's whole subject.
        string unqualified = Identity("ADT^A28^ADT_A05").Replace("MRN1^^^AUTH", "MRN1", StringComparison.Ordinal);

        ValidationResult v = Assert.Single(
            ValidateAs(PamIdentity, unqualified),
            r => r.Severity == Severity.Error);

        Assert.Equal("Profile-FieldRequired", v.RuleName);
        Assert.Equal("PID", v.Segment);
        Assert.Equal(3, v.FieldIndex);
        Assert.Contains("PID.3.4", v.Detail, StringComparison.Ordinal);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationItiPamProfileUsage)]
    public void AMergeCarryingAVisitIsReported()
    {
        // [ITI-30] marks PV1 not supported in the merge — "The PV1 segment is not supported by IHE in this
        // message" — even the pseudo-PV1 its create and update messages require. The same merge without it is
        // clean, so the finding is about the segment rather than about the message around it.
        const string Merge =
            "MSH|^~\\&|App|Fac|Rcv|RcvFac|20240101120000||ADT^A40^ADT_A39|MSG1|P|2.5.1\r"
            + "EVN||20240101120000\r"
            + "PID|||MRN1^^^AUTH||Doe^Jane^^^^^L\r"
            + "MRG|MRN0^^^AUTH";

        ValidationResult v = Assert.Single(ValidateAs(PamIdentity, Merge + "\rPV1||N"));

        Assert.Equal("Profile-SegmentNotSupported", v.RuleName);
        Assert.Equal("PV1", v.Segment);
        Assert.Equal(Severity.Error, v.Severity);
        Assert.Empty(ValidateAs(PamIdentity, Merge));
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationItiPamProfileUsage)]
    public void ThePublishedCreatePatientIsReportedExactlyWhereItDivergesFromItsOwnProfile()
    {
        // Two divergences, both between IHE artefacts: [ITI-30] marks PID-19, the SSN, not supported and the
        // sample carries "0" there; and it marks PID-5.6, the name's degree, not supported while the sample
        // values it "Monsi". Pinned rather than tolerated, for the reason ValidationItiPdqConformanceTests states.
        ValidationResult[] errors =
            [.. ValidateAs(PamIdentity, PublishedCreatePatient).Where(r => r.Severity == Severity.Error)];

        Assert.Equal(2, errors.Length);
        Assert.All(errors, r => Assert.Equal("Profile-FieldNotSupported", r.RuleName));
        Assert.Single(errors, r => r.Segment == Hl7Segments.Pid && r.FieldIndex == 19);
        Assert.Single(
            errors,
            r => r.Segment == Hl7Segments.Pid && r.Detail.Contains("PID.5.6", StringComparison.Ordinal));
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationItiPamProfileUsage)]
    public void ThePublishedAdmitDivergesOnlyFromBaseHl7()
    {
        // The admission satisfies its [ITI-31] profile. Its one error is against HL7's own Table 0211: MSH-18
        // names the character set 8859/15, which v2.5.1 does not list — a base-standard claim this target still
        // makes, and the reason the profile alone is not the whole verdict.
        ValidationResult error = Assert.Single(
            ValidateAs(PamEncounter, PublishedAdmit),
            r => r.Severity == Severity.Error);

        Assert.Equal("Field-Code", error.RuleName);
        Assert.Equal("MSH", error.Segment);
        Assert.Equal(18, error.FieldIndex);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfilesWithoutIdentifierApplyJointly)]
    public void EachProfileSharingAMessageTypeReportsWhatOnlyItStates()
    {
        // PIX [ITI-10] marks PV1-3 not supported and PAM [ITI-30] does not; PAM marks EVN-1 not supported and PIX
        // does not. Under a target applying both, a notification carrying both is reported for both — where a
        // single assumed profile would have answered for one and been silent on the other.
        string both = Identity("ADT^A31^ADT_A05", evn: "EVN|A31|20240101120000", pv1: "PV1||N|WARD^101^A");

        ValidationResult[] errors = [.. ValidateAs(PixAndPamIdentity, both).Where(r => r.Severity == Severity.Error)];

        Assert.Equal(2, errors.Length);
        ValidationResult location = Assert.Single(errors, r => r.Segment == Hl7Segments.Pv1 && r.FieldIndex == 3);
        ValidationResult eventType = Assert.Single(errors, r => r.Segment == Hl7Segments.Evn && r.FieldIndex == 1);
        Assert.EndsWith("(stated by iti-pix)", location.Detail, StringComparison.Ordinal);
        Assert.EndsWith("(stated by iti-pam-identity)", eventType.Detail, StringComparison.Ordinal);

        // The controls: each profile alone reports only its own claim, so the pair above is the union.
        Assert.DoesNotContain(ValidateAs(PamIdentity, both), r => r.Segment == Hl7Segments.Pv1);
        Assert.DoesNotContain(ValidateAs(Pix, both), r => r.Segment == Hl7Segments.Evn);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfilesWithoutIdentifierApplyJointly)]
    public void ADefectBothProfilesStateIsReportedOnceNamingBoth()
    {
        // Both require PID-5. One defect, one finding — and it says whose claim it failed.
        ValidationResult v = Assert.Single(
            ValidateAs(
                PixAndPamIdentity,
                "MSH|^~\\&|App|Fac|Rcv|RcvFac|20240101120000||ADT^A31^ADT_A05|MSG1|P|2.5.1\r"
                + "EVN||20240101120000\r"
                + "PID|||MRN1^^^AUTH\r"
                + "PV1||N"),
            r => r.Severity == Severity.Error);

        Assert.Equal("Profile-FieldRequired", v.RuleName);
        Assert.Equal(5, v.FieldIndex);
        Assert.EndsWith("(stated by iti-pam-identity, iti-pix)", v.Detail, StringComparison.Ordinal);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfilesWithoutIdentifierApplyJointly)]
    public void AMessageNoProfileCanIdentifyIsNotReportedAsAmbiguous()
        // Neither ITI profile publishes an MSH-21 constraint, so there is no choice for a message to fail to make:
        // both claims apply. Ambiguity is reserved for profiles that could be told apart and were not.
        => Assert.DoesNotContain(
            ValidateAs(PixAndPamIdentity, Identity("ADT^A31^ADT_A05")),
            r => r.RuleName == "Profile-Ambiguous");

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfilesWithoutIdentifierApplyJointly)]
    public void AFindingFromASingleAppliedProfileNamesNoProfile()
    {
        // Attribution is for a target where more than one profile spoke. With one, the detail is unchanged.
        ValidationResult v = Assert.Single(
            ValidateAs(PamIdentity, Identity("ADT^A31^ADT_A05", evn: "EVN|A31|20240101120000")),
            r => r.Severity == Severity.Error);

        Assert.DoesNotContain("stated by", v.Detail, StringComparison.Ordinal);
    }

    #endregion
}
