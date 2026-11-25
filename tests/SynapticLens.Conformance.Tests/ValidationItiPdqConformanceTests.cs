using SynapticLens.Conformance.Tests.Common;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Conformance.Tests;

/// <summary>
/// IHE ITI PDQ: which messages the demographics query transaction admits, and the usage its published profile
/// states about them.
/// </summary>
public class ValidationItiPdqConformanceTests : ValidationConformanceBase
{
    #region Non-Public Data Members

    // The query IHE publishes beside the profile, verbatim. Held as a const with explicit \r rather than read
    // from the stored file: HL7's separator is CR, and a message read off disk as LF-terminated text parses as
    // one segment and places against anything.
    private const string PublishedQuery =
        "MSH|^~\\&|EHR_TIANI-SPIRIT|TIANI-SPIRIT|MESA_ADT|XYZ_HOSPITAL|20070417095538+0200||QBP^Q22|203|P|2.5||||||8859/1\r"
        + "QPD|QRY_PDQ_1001^Query By Name^IHEDEMO|TIANI-0.0|@PID.5.1^MOORE~@PID.5.2^CHIP||IHE\r"
        + "RCP|I|20^RD";

    #endregion

    #region Non-Public Properties/Methods

    private static Hl7Standard Pdq { get; } =
        new(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.ItiPdq)]);

    /// <summary>
    /// A demographics query of the given message type, in the shape ITI-21's own example uses.
    /// </summary>
    private static string Query(string msgType)
        => $"MSH|^~\\&|App|Fac|Rcv|RcvFac|20240101120000||{msgType}|MSG1|P|2.5.1\r"
            + "QPD|IHE PDQ Query|Q1|@PID.5.1.1^DOE\r"
            + "RCP|I";

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Theory]
    [InlineData("QBP^Q22^QBP_Q21", true)] // [ITI-21] the demographics query
    [InlineData("RSP^K22^RSP_K21", true)] // the response a supplier returns
    [InlineData("ACK^J01^ACK", true)] // the acknowledgement published beside them
    [InlineData("QBP^Q22", false)] // these profiles require MSH-9.3, so code and trigger alone is not enough
    [InlineData("QBP^Q23^QBP_Q21", false)] // PIX's query — a different profile's transaction
    [InlineData("MDM^T02^MDM_T02", false)]
    [Requirement(ConformanceRequirements.ValidationItiPdqMessageTypes)]
    public void PdqAcceptsItsOwnMessagesAndNothingElse(string msgType, bool accepted)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(Pdq, Query(msgType));

        Assert.Equal(accepted, !results.Any(r => r.RuleName == "MSH-FieldValue" && r.FieldIndex == 9));
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationItiPdqProfileUsage)]
    public void ADemographicsFieldNamedWithoutAValueIsReported()
    {
        // QPD-3 is a QIP whose component 1 names the field to match on and component 2 the value to match it
        // against, both required. Naming a field and giving nothing to compare is what the profile rejects — and
        // it is only visible because this format states component usage on the field rather than on a data type.
        IReadOnlyList<ValidationResult> results = ValidateAs(
            Pdq,
            Query("QBP^Q22^QBP_Q21").Replace("@PID.5.1.1^DOE", "@PID.5.1.1", StringComparison.Ordinal));

        ValidationResult v = Assert.Single(
            results,
            r => r.RuleName == "Profile-FieldRequired" && r.Segment == Hl7Segments.Qpd);
        Assert.Equal(3, v.FieldIndex);
        Assert.Contains("QPD.3.2", v.Detail, StringComparison.Ordinal);
        Assert.Equal(Severity.Error, v.Severity);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationItiPdqProfileUsage)]
    public void ThePublishedQueryIsReportedExactlyWhereItDivergesFromItsOwnProfile()
    {
        // IHE publishes this query beside the profile, and the two disagree: the profile marks all three
        // components of MSH-9 required, and the message sends two. HL7 v2.5.1 says the same of MSH-9.3 on its
        // own authority, which is the warning below.
        //
        // Recorded rather than smoothed away, exactly as ACM's reference alert and IPEC's rejected codes are:
        // the profile is the authority on what its transaction admits, and loosening a rule so one example
        // passes would stop it catching the error it exists for. The divergence is stated in the provenance file
        // beside the stored source.
        IReadOnlyList<ValidationResult> results = ValidateAs(Pdq, PublishedQuery);

        ValidationResult error = Assert.Single(results, r => r.Severity == Severity.Error);
        Assert.Equal("MSH-FieldValue", error.RuleName);
        Assert.Equal(9, error.FieldIndex);

        ValidationResult warning = Assert.Single(results, r => r.Severity == Severity.Warning);
        Assert.Equal("Component-Required", warning.RuleName);
        Assert.Contains("MSH.9.3", warning.Detail, StringComparison.Ordinal);
    }

    #endregion
}
