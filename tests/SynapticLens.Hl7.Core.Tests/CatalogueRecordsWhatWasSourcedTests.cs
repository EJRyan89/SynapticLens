using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// Every catalogued profile still records the values that were sourced for it.
/// </summary>
/// <remarks>
/// The catalogue's strings are not labels. <c>MessageProfileIdentifier</c> is what the validator matches MSH-21
/// against, <c>MessageTypes</c> is what narrows both the validator's pinned MSH-9 set and the Generator's menu,
/// and <c>TfRevision</c> is the recorded provenance of the constraints. Each was read out of a published
/// document or a publisher's reference message once and can never be re-derived from the code, so a typo in any
/// of them is silent: the profile still loads, still validates, and quietly measures messages against an
/// identity nobody published.
/// <para>
/// Nothing asserted these before. Twenty-one test files reference the catalogue and every one of them *uses* it,
/// so mutating any of these literals left the whole suite green — twenty-four surviving mutants in one file,
/// which is what surfaced the gap.
/// </para>
/// <para>
/// Expectations are independent literals rather than the production constants, so this cannot pass by agreeing
/// with itself. It sits in the unit suite rather than the conformance one deliberately: the guarantee is that
/// *our record* holds what was sourced, which is a contract with our own consumers, and it joins
/// <see cref="EmbeddedProfilesAreCataloguedTests"/> and <c>ProfileMessageTypePinTests</c> in doing that. Whether
/// a message with the wrong MSH-21 is rejected is the conformance claim, and that is tested there.
/// </para>
/// </remarks>
public class CatalogueRecordsWhatWasSourcedTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    private static IheProfileInfo Profile(string id)
        => IheProfileCatalogue.Known.Single(p => p.Id == id);

    #endregion

    #region Public Interface

    /// <summary>
    /// One row per catalogued profile: id, display name, TF revision, and MSH-21 message profile identifier.
    /// </summary>
    public static TheoryData<string, string, string?, string?> SourcedIdentity()
        => new()
        {
            { "iti-common", "IHE ITI common constraints", null, null },
            { "iti-pdq", "IHE ITI PDQ — Patient Demographics Query [ITI-21]", "IHE profile 2.4 (DRAFT)", null },
            {
                "iti-pix", "IHE ITI PIX — Patient Identifier Cross-referencing [ITI-8, ITI-9, ITI-10]",
                "IHE profile 2.3 (DRAFT)", null
            },
            {
                "iti-pam-identity", "IHE ITI PAM — Patient Identity Management [ITI-30]", "IHE profile 2.3.1 (DRAFT)",
                null
            },
            {
                "iti-pam-encounter", "IHE ITI PAM — Patient Encounter Management [ITI-31]", "IHE profile 8.0 (DRAFT)",
                null
            },
            { "pcd-common", "IHE PCD common constraints", "DEV TF-2 Rev 10.0", null },
            {
                "pcd-dec", "IHE PCD DEC — Communicate PCD Data [PCD-01]", "DEV TF-2 Rev 10.0",
                "IHE_PCD_001^IHE PCD^1.3.6.1.4.1.19376.1.6.4.1^ISO"
            },
            {
                "pcd-acm", "IHE PCD ACM — Alert Communication [PCD-04, PCD-05]", "DEV TF-2 Rev 10.0",
                "^^1.3.6.1.4.1.19376.1.6.4.4^ISO"
            },
            {
                "pcd-ipec", "IHE PCD IPEC — Infusion Pump Event Communication [PCD-10]", "PCD Revision 10.0 2025",
                "IHE_PCD_010^IHEPCD^1.3.6.1.4.1.19376.1.6.1.10.1^ISO"
            },
            {
                "pcd-idco", "IHE PCD IDCO — Implantable Device Cardiac Observation [PCD-09]",
                "PCD Revision 10.0 2025", "IHE_PCD_009^IHE PCD^1.3.6.1.4.1.19376.1.6.1.9.1^ISO"
            },
            {
                "pcd-piv", "IHE PCD PIV — Point-of-care Infusion Verification [PCD-03]", "PCD Revision 10.0 2025",
                "IHE_PCD_O15^IHE PCD^1.3.6.1.4.1.19376.1.6.1.3.1^ISO"
            },
            {
                "pcd-memdmc", "IHE PCD MEMDMC — Device Management Communication [PCD-15]",
                "PCD Revision 10.0 2025", "IHE_PCD_015^IHE PCD^1.3.6.1.4.1.19376.1.6.1.15.1^ISO"
            },
            {
                "pcd-memls", "IHE PCD MEMLS — Location Services [PCD-16]", "PCD Revision 10.0 2025",
                "IHE_PCD_016^IHE PCD^1.3.6.1.4.1.19376.1.6.1.16.1^ISO"
            },
            {
                "pcd-pcim",
                "IHE PCD PCIM — Patient Care Device Infrastructure Management [DEV-19, DEV-51, DEV-52]",
                "PCD Revision 10.0 2025", null
            },
        };

    /// <summary>
    /// One row per catalogued profile: id, and the MSH-9 values the profile admits.
    /// </summary>
    public static TheoryData<string, string[]> SourcedMessageTypes()
        => new()
        {
            { "iti-common", [] },
            { "iti-pdq", ["QBP^Q22^QBP_Q21", "RSP^K22^RSP_K21", "ACK^J01^ACK"] },
            {
                // The feed in both spellings, including the pre-admission as HL7 v2.3.1 structures it; the query,
                // its response and the notification qualified only. Each list is transcribed from the profiles'
                // MSH-9.3 usage, not from the catalogue.
                "iti-pix",
                [
                    "ADT^A01^ADT_A01", "ADT^A01", "ADT^A04^ADT_A01", "ADT^A04", "ADT^A05^ADT_A01", "ADT^A05",
                    "ADT^A08^ADT_A01", "ADT^A08", "ADT^A40^ADT_A39", "ADT^A40", "ADT^A31^ADT_A05",
                    "QBP^Q23^QBP_Q21", "RSP^K23^RSP_K23",
                    "ACK^A01^ACK", "ACK^A01", "ACK^A04^ACK", "ACK^A04", "ACK^A05^ACK", "ACK^A05",
                    "ACK^A08^ACK", "ACK^A08", "ACK^A40^ACK", "ACK^A40", "ACK^A31^ACK", "ACK^A31",
                ]
            },
            {
                // ITI TF-2 §3.30.6's static definitions, in that section's order.
                "iti-pam-identity",
                [
                    "ADT^A28^ADT_A05", "ADT^A31^ADT_A05", "ADT^A47^ADT_A30", "ADT^A40^ADT_A39",
                    "ADT^A24^ADT_A24", "ADT^A37^ADT_A37",
                    "ACK^A28^ACK", "ACK^A31^ACK", "ACK^A47^ACK", "ACK^A40^ACK", "ACK^A24^ACK", "ACK^A37^ACK",
                ]
            },
            {
                // ITI TF-2 §3.31.7's message types, ADT^Z40 excluded as the section values it ADT^A40.
                "iti-pam-encounter",
                [
                    "ADT^A01^ADT_A01", "ADT^A02^ADT_A02", "ADT^A03^ADT_A03", "ADT^A04^ADT_A01", "ADT^A05^ADT_A05",
                    "ADT^A06^ADT_A06", "ADT^A07^ADT_A06", "ADT^A08^ADT_A01", "ADT^A09^ADT_A09", "ADT^A10^ADT_A09",
                    "ADT^A11^ADT_A09", "ADT^A12^ADT_A12", "ADT^A13^ADT_A01", "ADT^A14^ADT_A05", "ADT^A15^ADT_A15",
                    "ADT^A16^ADT_A16", "ADT^A21^ADT_A21", "ADT^A22^ADT_A21", "ADT^A25^ADT_A21", "ADT^A26^ADT_A21",
                    "ADT^A27^ADT_A21", "ADT^A32^ADT_A21", "ADT^A33^ADT_A21", "ADT^A38^ADT_A38", "ADT^A40^ADT_A39",
                    "ADT^A44^ADT_A43", "ADT^A52^ADT_A52", "ADT^A53^ADT_A52", "ADT^A54^ADT_A54", "ADT^A55^ADT_A52",
                    "ADT^Z99^ADT_A01",
                    "ACK^A01^ACK", "ACK^A02^ACK", "ACK^A03^ACK", "ACK^A04^ACK", "ACK^A05^ACK", "ACK^A06^ACK",
                    "ACK^A07^ACK", "ACK^A08^ACK", "ACK^A09^ACK", "ACK^A10^ACK", "ACK^A11^ACK", "ACK^A12^ACK",
                    "ACK^A13^ACK", "ACK^A14^ACK", "ACK^A15^ACK", "ACK^A16^ACK", "ACK^A21^ACK", "ACK^A22^ACK",
                    "ACK^A25^ACK", "ACK^A26^ACK", "ACK^A27^ACK", "ACK^A32^ACK", "ACK^A33^ACK", "ACK^A38^ACK",
                    "ACK^A40^ACK", "ACK^A44^ACK", "ACK^A52^ACK", "ACK^A53^ACK", "ACK^A54^ACK", "ACK^A55^ACK",
                    "ACK^Z99^ACK",
                ]
            },
            { "pcd-common", [] },
            { "pcd-dec", ["ORU^R01^ORU_R01"] },
            { "pcd-acm", ["ORU^R40^ORU_R40", "ORA^R41^ORA_R41"] },
            { "pcd-ipec", ["ORU^R42^ORU_R01"] },
            { "pcd-idco", ["ORU^R01^ORU_R01"] },
            { "pcd-piv", ["RGV^O15^RGV_O15", "RRG^O16^RRG_O16"] },
            { "pcd-memdmc", ["ORU^R44^ORU_R44"] },
            { "pcd-memls", ["ORU^R45^ORU_R45"] },
            { "pcd-pcim", ["QSB^Z66^QSB_Q16", "QSX^J66^QSX_J01", "ORU^R01^ORU_R01"] },
        };

    /// <summary>
    /// One row per catalogued profile: id, and the IHE transactions the profile defines.
    /// </summary>
    public static TheoryData<string, string[]> SourcedTransactions()
        => new()
        {
            { "iti-common", [] },
            { "iti-pdq", ["ITI-21"] },
            { "iti-pix", ["ITI-8", "ITI-9", "ITI-10"] },
            { "iti-pam-identity", ["ITI-30"] },
            { "iti-pam-encounter", ["ITI-31"] },
            { "pcd-common", [] },
            { "pcd-dec", ["PCD-01"] },
            { "pcd-acm", ["PCD-04", "PCD-05"] },
            { "pcd-ipec", ["PCD-10"] },
            { "pcd-idco", ["PCD-09"] },
            { "pcd-piv", ["PCD-03"] },
            { "pcd-memdmc", ["PCD-15"] },
            { "pcd-memls", ["PCD-16"] },
            { "pcd-pcim", ["DEV-19", "DEV-51", "DEV-52"] },
        };

    #endregion

    #region Test Methods

    [Theory]
    [MemberData(nameof(SourcedIdentity))]
    public void ProfileRecordsItsSourcedIdentity(string id, string displayName, string? tfRevision, string? msh21)
    {
        IheProfileInfo profile = Profile(id);

        Assert.Equal(displayName, profile.DisplayName);
        Assert.Equal(tfRevision, profile.TfRevision);
        Assert.Equal(msh21, profile.MessageProfileIdentifier);
    }

    [Theory]
    [MemberData(nameof(SourcedMessageTypes))]
    public void ProfileRecordsTheMessageTypesItAdmits(string id, string[] messageTypes)
        => Assert.Equal(messageTypes, Profile(id).MessageTypes ?? []);

    [Theory]
    [MemberData(nameof(SourcedTransactions))]
    public void ProfileRecordsTheTransactionsItDefines(string id, string[] transactions)
        => Assert.Equal(transactions, Profile(id).Transactions ?? []);

    /// <summary>
    /// A profile names transactions exactly when it names message types, so the two never disagree about whether
    /// a profile carries a transaction of its own.
    /// </summary>
    /// <remarks>
    /// They are two identities for one thing — the IHE transaction number an integrator quotes, and the MSH-9 it
    /// travels as — so a profile holding one and not the other is a catalogue entry half filled in. The picker
    /// groups on it: a profile with no transactions renders as a common layer, and one that named message types
    /// while declining transactions would be filed under the wrong heading while validating perfectly.
    /// </remarks>
    [Fact]
    public void AProfileNamesTransactionsExactlyWhenItNamesMessageTypes()
    {
        string[] disagreeing =
        [
            .. IheProfileCatalogue.Known
                .Where(p => (p.Transactions is null) != (p.MessageTypes is null))
                .Select(p => p.Id)
                .Order(),
        ];

        Assert.Empty(disagreeing);
    }

    /// <summary>
    /// The two common layers are the only profiles that name no message type, and they say so by holding null.
    /// </summary>
    /// <remarks>
    /// The distinction is load-bearing rather than cosmetic: a common layer constrains the MSH of whatever it is
    /// layered under, so it rules no type in or out, while an empty list on a transaction profile would mean it
    /// admits nothing at all. Reading them as the same value is how a profile comes to withhold every message
    /// type it exists to carry.
    /// </remarks>
    [Fact]
    public void OnlyTheCommonLayersDeclineToNameAMessageType()
    {
        string[] withoutMessageTypes =
            [.. IheProfileCatalogue.Known.Where(p => p.MessageTypes is null).Select(p => p.Id).Order()];

        Assert.Equal(["iti-common", "pcd-common"], withoutMessageTypes);
    }

    /// <summary>
    /// Every transaction profile layers on its own domain's common constraints, and the common layers require
    /// nothing.
    /// </summary>
    [Fact]
    public void EveryTransactionProfileRequiresItsDomainsCommonLayer()
    {
        string[] withoutRequirements =
            [.. IheProfileCatalogue.Known.Where(p => p.Requires is null).Select(p => p.Id).Order()];
        IheProfileInfo[] transactions =
            [.. IheProfileCatalogue.Known.Where(p => p.Requires is not null)];

        Assert.Equal(["iti-common", "pcd-common"], withoutRequirements);

        // Which layer is expected comes from the id's own prefix rather than from IheProfileInfo.Domain: the
        // domain is a field of the thing under test, so reading it here would let a miscatalogued profile agree
        // with itself.
        foreach (IheProfileInfo profile in transactions)
        {
            string[] expected = profile.Id.StartsWith("iti-", StringComparison.Ordinal)
                ? ["iti-common"]
                : ["pcd-common"];
            Assert.Equal(expected, profile.Requires);
        }
    }

    /// <summary>
    /// Every profile states the version its own publisher defined it over: v2.6 for the PCD transactions,
    /// v2.5.1 for the ITI ones.
    /// </summary>
    /// <remarks>
    /// Pinned because the validator reads it to decide whether a profile can speak about a message at all: DEC
    /// being defined over v2.6 is what makes <c>GeneratableTypesFor</c> return nothing for a v2.5.1 target, and
    /// nothing else in the suite catches a version quietly changing.
    /// <para>
    /// The ITI artefacts declare <c>HL7Version="2.5"</c>, and v2.5.1 is v2.5 plus errata — so v2.5.1 is both the
    /// honest reading and the edition whose attribute tables this build holds. A profile recorded over a version
    /// the build has no tables for would be a target nothing could be judged against.
    /// </para>
    /// </remarks>
    [Fact]
    public void EveryProfileStatesTheVersionItsPublisherDefinedItOver()
    {
        IheProfileInfo[] versioned = [.. IheProfileCatalogue.Known.Where(p => p.DefinedOverVersion is not null)];

        Assert.Equal(12, versioned.Length);
        Assert.All(
            versioned.Where(p => p.Id.StartsWith("pcd-", StringComparison.Ordinal)),
            p => Assert.Equal(Hl7Version.V26, p.DefinedOverVersion));
        Assert.All(
            versioned.Where(p => p.Id.StartsWith("iti-", StringComparison.Ordinal)),
            p => Assert.Equal(Hl7Version.V251, p.DefinedOverVersion));
    }

    /// <summary>
    /// The catalogue holds exactly the profiles listed here, so adding one without pinning it fails.
    /// </summary>
    /// <remarks>
    /// Without this the theories above would silently stop covering a new entry: they range over their own rows
    /// rather than over the catalogue, so an unpinned profile is one nothing asserts.
    /// </remarks>
    [Fact]
    public void TheCatalogueHoldsExactlyTheProfilesPinnedHere()
    {
        string[] catalogued = [.. IheProfileCatalogue.Known.Select(p => p.Id).Order()];

        Assert.Equal(
            [
                "iti-common", "iti-pam-encounter", "iti-pam-identity", "iti-pdq", "iti-pix", "pcd-acm",
                "pcd-common", "pcd-dec", "pcd-idco", "pcd-ipec", "pcd-memdmc", "pcd-memls", "pcd-pcim", "pcd-piv",
            ],
            catalogued);
    }

    #endregion
}
