using SynapticLens.Conformance.Tests.Common;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Conformance.Tests;

/// <summary>
/// IHE ITI PIX: which messages its three transactions admit, and the usage its published profiles state about
/// the feed, the query and the update notification.
/// </summary>
public class ValidationItiPixConformanceTests : ValidationConformanceBase
{
    #region Non-Public Data Members

    // The query response and the update notification IHE publishes beside the profiles, verbatim, with explicit
    // \r for the reason ValidationItiPdqConformanceTests gives.
    private const string PublishedQueryResponse =
        "MSH|^~\\&|Ashvins|Ashvins AMPI|OF_KODAK|KODAK|20070416155840.9781||RSP^K23^RSP_K23|631|P|2.3.1||||||8859/1\r"
        + "MSA|AA|\r"
        + "QAK|99999|OK\r"
        + "QPD|QRY_1001^Query for Corresponding Identifiers^IHEDEMO|99999|101^^^BERLIN&1.3.6.1.4.1.21367.2007.2.1&ISO^PI\r"
        + "PID|||101^^^HIMSS2005&1.3.6.1.4.1.21367.2007.2.1&ISO~9888800003^^^KOOF&&||~^^^^^S";

    private const string PublishedUpdateNotification =
        "MSH|^~\\&|ICW_MPI|ICW|EHR_SQLI|SQLI|20070418111917||ADT^A31^ADT_A05|205064|P|2.5\r"
        + "EVN||20070418111917\r"
        + "PID|||27^^^SQEH&1.3.6.1.4.1.21367.2007.2.3.33&ISO~jks2214^^^IBEH&1.3.6.1.4.1.21367.2007.2.3.18&ISO||\r"
        + "PV1||N";

    #endregion

    #region Non-Public Properties/Methods

    private static Hl7Standard Pix { get; } =
        new(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.ItiPix)]);

    /// <summary>
    /// A patient identity feed of the given message type.
    /// </summary>
    private static string Feed(string msgType)
        => $"MSH|^~\\&|App|Fac|Rcv|RcvFac|20240101120000||{msgType}|MSG1|P|2.5.1\r"
            + "EVN||20240101120000\r"
            + "PID|1||MRN1^^^AUTH||Doe^Jane^^^^^L\r"
            + "PV1|1|I";

    /// <summary>
    /// A PIX query asking about one patient identifier, with the assigning authority ITI-9 requires.
    /// </summary>
    private static string IdentifierQuery(string identifier)
        => $"MSH|^~\\&|App|Fac|Rcv|RcvFac|20240101120000||QBP^Q23^QBP_Q21|MSG1|P|2.5.1\r"
            + $"QPD|IHE PIX Query|Q1|{identifier}\r"
            + "RCP|I";

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Theory]
    [InlineData("ADT^A01^ADT_A01", true)] // [ITI-8] the feed
    [InlineData("ADT^A01", true)] // and the same feed message without MSH-9.3, which its profile leaves optional
    [InlineData("ADT^A40^ADT_A39", true)] // the merge
    [InlineData("QBP^Q23^QBP_Q21", true)] // [ITI-9] the identifier query
    [InlineData("RSP^K23^RSP_K23", true)] // its response
    [InlineData("ADT^A31^ADT_A05", true)] // [ITI-10] the update notification
    [InlineData("ACK^A01^ACK", true)] // the feed's acknowledgement
    [InlineData("ADT^A05^ADT_A01", true)] // the pre-admission, carried by ADT_A01 as HL7 v2.3.1 assigned it
    [InlineData("ADT^A05", true)] // and without MSH-9.3, as for the rest of the feed
    [InlineData("ADT^A31", false)] // the notification's profile *does* require MSH-9.3
    [InlineData("ADT^A05^ADT_A05", false)] // v2.5.1's structure for A05, which [ITI-8] does not use — see ItiPix
    [InlineData("QBP^Q22^QBP_Q21", false)] // PDQ's query — a different profile's transaction
    [InlineData("MDM^T02^MDM_T02", false)]
    [Requirement(ConformanceRequirements.ValidationItiPixMessageTypes)]
    public void PixAcceptsItsThreeTransactionsAndNothingElse(string msgType, bool accepted)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(Pix, Feed(msgType));

        Assert.Equal(accepted, !results.Any(r => r.RuleName == "MSH-FieldValue" && r.FieldIndex == 9));
    }

    [Theory]
    [InlineData("ADT^A01^ADT_A01")]
    [InlineData("ADT^A01")] // MSH-9.3 left out, which the feed's profile permits — so its usage still applies
    [Requirement(ConformanceRequirements.ValidationItiPixProfileUsage)]
    public void AFeedMessageIsJudgedAgainstItsProfileWhicheverSpellingItUses(string msgType)
    {
        // [ITI-8] requires PID-5.7, the name type code. A feed message is a feed message whether or not it names
        // its structure, and the profile admits both spellings, so both must meet its usage.
        ValidationResult v = Assert.Single(
            ValidateAs(
                Pix,
                $"MSH|^~\\&|App|Fac|Rcv|RcvFac|20240101120000||{msgType}|MSG1|P|2.5.1\r"
                + "EVN||20240101120000\r"
                + "PID|||MRN1^^^AUTH||Doe^Jane\r"
                + "PV1||I"),
            r => r.Severity == Severity.Error);

        Assert.Equal("Profile-FieldRequired", v.RuleName);
        Assert.Contains("PID.5.7", v.Detail, StringComparison.Ordinal);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationItiPixProfileUsage)]
    public void AnIdentifierQueryWithoutItsAssigningAuthorityIsReported()
    {
        // QPD-3 is a CX whose component 1 is the id and component 4 the assigning authority that qualifies it,
        // both required: an id alone does not say whose id it is, which is the whole subject of a
        // cross-referencing query. The same field's component 4 is what the generator populates.
        ValidationResult v = Assert.Single(
            ValidateAs(Pix, IdentifierQuery("MRN1")),
            r => r.RuleName == "Profile-FieldRequired" && r.Segment == Hl7Segments.Qpd);

        Assert.Equal(3, v.FieldIndex);
        Assert.Contains("QPD.3.4", v.Detail, StringComparison.Ordinal);
        Assert.Equal(Severity.Error, v.Severity);

        // And the qualified form draws nothing, which is what says the rule reads the component rather than
        // merely firing on the field.
        Assert.DoesNotContain(
            ValidateAs(Pix, IdentifierQuery("MRN1^^^AUTH")),
            r => r.RuleName == "Profile-FieldRequired" && r.Segment == Hl7Segments.Qpd);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationItiPixProfileUsage)]
    public void AnUpdateNotificationValuingTheAssignedLocationIsReported()
    {
        // [ITI-10] marks PV1-3 not supported: an update notification says who the patient is, not where they
        // are. This is the claim the generator's A31 shape is built to satisfy.
        ValidationResult v = Assert.Single(
            ValidateAs(
                Pix,
                "MSH|^~\\&|App|Fac|Rcv|RcvFac|20240101120000||ADT^A31^ADT_A05|MSG1|P|2.5.1\r"
                + "EVN||20240101120000\r"
                + "PID|||MRN1^^^AUTH||Doe^Jane^^^^^L\r"
                + "PV1||I|WARD^101^A"),
            r => r.RuleName == "Profile-FieldNotSupported" && r.Segment == Hl7Segments.Pv1);

        Assert.Equal(3, v.FieldIndex);
        Assert.Equal(Severity.Error, v.Severity);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationItiPixProfileUsage)]
    public void ThePublishedQueryResponseIsReportedExactlyWhereItDivergesFromItsOwnProfile()
    {
        // Two divergences, both between IHE artefacts: the profile requires MSA-2, the control id being
        // answered, and the message leaves it empty; and it marks PID-5.6 not supported while the message
        // values it. Pinned rather than tolerated, for the reason ValidationItiPdqConformanceTests states.
        ValidationResult[] errors =
            [.. ValidateAs(Pix, PublishedQueryResponse).Where(r => r.Severity == Severity.Error)];

        Assert.Equal(2, errors.Length);
        Assert.Single(
            errors,
            r => r.RuleName == "Profile-FieldRequired" && r.Segment == Hl7Segments.Msa && r.FieldIndex == 2);
        Assert.Single(
            errors,
            r => r.RuleName == "Profile-FieldNotSupported"
                && r.Segment == Hl7Segments.Pid
                && r.Detail.Contains("PID.5.6", StringComparison.Ordinal));
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationItiPixProfileUsage)]
    public void ThePublishedUpdateNotificationIsReportedExactlyWhereItDivergesFromItsOwnProfile()
    {
        // One divergence: [ITI-10] requires PID-5 and the publisher's own notification carries no name at all.
        ValidationResult error = Assert.Single(
            ValidateAs(Pix, PublishedUpdateNotification),
            r => r.Severity == Severity.Error);

        Assert.Equal("Profile-FieldRequired", error.RuleName);
        Assert.Equal("PID", error.Segment);
        Assert.Equal(5, error.FieldIndex);
    }

    #endregion
}
