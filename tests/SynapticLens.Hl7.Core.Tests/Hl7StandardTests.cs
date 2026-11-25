using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// The conformance-target model — a base HL7 version plus the set of applied IHE profiles — and the validator
/// seam that carries it. These pin the baseline (v2.5 + the IHE ITI common profile), the wire value, and the
/// catalogue's known-set discipline that keeps an applied profile from claiming rules the build doesn't have.
/// </summary>
public class Hl7StandardTests
{
    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// The default target is DEC over v2.6, and so applies the PCD common layer DEC is built on.
    /// </summary>
    /// <remarks>
    /// The toolbox exists for the IHE PCD device profiles and DEC (PCD-01) is the transaction the primary use case
    /// sends, so a default that judged a device's reports by the ITI routing rules instead reported findings the
    /// device's own profile does not make. Independent literals rather than the catalogue constants, so a renamed
    /// id cannot keep this passing.
    /// </remarks>
    [Fact]
    public void DefaultIsDecOverV26()
    {
        Assert.Equal(Hl7Version.V26, Hl7Standard.Default.Version);
        Assert.Equal(["pcd-dec"], Hl7Standard.Default.Profiles.Select(p => p.ProfileId));
        Assert.True(Hl7Standard.Default.Applies("pcd-common"));
        Assert.False(Hl7Standard.Default.Applies("iti-common"));
    }

    [Fact]
    public void AProfileThatIsNotAppliedDoesNotMatch()
    {
        Hl7Standard baseOnly = new(Hl7Version.V251, []);
        Assert.False(baseOnly.Applies("iti-common"));
        // A profile nobody applied never matches, even on the default target.
        Assert.False(Hl7Standard.Default.Applies("pcd-acm"));
    }

    [Fact]
    public void AppliedProfilesCarryTheirRevisionAndContentModules()
    {
        // Revision + content modules are unpopulated until a profile's constraints are sourced, but the shape
        // carries them so a sourced profile needs no reshaping of the wire.
        AppliedProfile bare = new("iti-common");
        Assert.Null(bare.TfRevision);
        Assert.Null(bare.ContentModules);

        AppliedProfile sourced = new("pcd-dec", "DEV TF-2 Rev 10.0", ["wcm"]);
        Assert.Equal("DEV TF-2 Rev 10.0", sourced.TfRevision);
        Assert.Equal(["wcm"], sourced.ContentModules);
    }

    [Fact]
    public void TheCatalogueListsOnlyImplementedProfiles()
    {
        // The known set is the guard against a selected profile silently validating nothing: a profile appears
        // only once its constraints are sourced and conformance-tested.
        Assert.True(IheProfileCatalogue.IsKnown("iti-common"));
        Assert.True(IheProfileCatalogue.IsKnown("pcd-common"));
        Assert.True(IheProfileCatalogue.IsKnown("pcd-dec"));
        Assert.True(IheProfileCatalogue.IsKnown("pcd-acm"));
        Assert.True(IheProfileCatalogue.IsKnown("pcd-ipec"));
        Assert.True(IheProfileCatalogue.IsKnown("pcd-idco"));
        Assert.True(IheProfileCatalogue.IsKnown("pcd-piv"));
        Assert.True(IheProfileCatalogue.IsKnown("pcd-memdmc"));
        Assert.True(IheProfileCatalogue.IsKnown("pcd-memls"));
        Assert.True(IheProfileCatalogue.IsKnown("pcd-pcim"));
        Assert.True(IheProfileCatalogue.IsKnown("iti-pdq"));
        Assert.True(IheProfileCatalogue.IsKnown("iti-pix"));
        Assert.True(IheProfileCatalogue.IsKnown("iti-pam-identity"));
        Assert.True(IheProfileCatalogue.IsKnown("iti-pam-encounter"));

        // PAM is catalogued per transaction, so the profile's own name is not an id.
        Assert.False(IheProfileCatalogue.IsKnown("iti-pam"));

        // A content module is not a profile, however it is spelled — the two catalogues stay distinct.
        Assert.False(IheProfileCatalogue.IsKnown("wcm"));

        Assert.Equal(
            [
                "iti-common", "iti-pam-encounter", "iti-pam-identity", "iti-pdq", "iti-pix", "pcd-acm",
                "pcd-common", "pcd-dec", "pcd-idco", "pcd-ipec", "pcd-memdmc", "pcd-memls", "pcd-pcim", "pcd-piv",
            ],
            IheProfileCatalogue.Known.Select(p => p.Id).OrderBy(id => id, StringComparer.Ordinal));
        Assert.Equal(IheDomain.IhePcd, IheProfileCatalogue.Known.Single(p => p.Id == "pcd-common").Domain);
    }

    [Fact]
    public void DecIsDefinedOverThePcdCommonLayer()
    {
        // DEC's MSH usage *is* Appendix B.1, so the catalogue records the dependency and applying DEC pulls the
        // common layer in with it — otherwise ticking DEC alone would check less than the profile claims.
        IheProfileInfo dec = IheProfileCatalogue.Known.Single(p => p.Id == "pcd-dec");
        Assert.Equal(["pcd-common"], dec.Requires);

        Hl7Standard decOnly = new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdDec)]);
        Assert.True(decOnly.Applies(IheProfileCatalogue.PcdCommon));
        Assert.True(decOnly.Applies(IheProfileCatalogue.PcdDec));
        Assert.False(decOnly.Applies(IheProfileCatalogue.ItiCommon)); // unrelated layer, not pulled in
    }

    /// <summary>
    /// A profile that defines transactions states the HL7 version they are defined over; a layer states none.
    /// </summary>
    /// <remarks>
    /// <c>DefinedOverVersion</c> became load-bearing when <c>TargetWarnings</c> started reading it, and a null
    /// there fails <em>silently</em>: the profile simply stops being checked for version coherence, every gate
    /// stays green, and an incoherent target is reported for its siblings but not for it. Nothing else would
    /// notice, which is what this exists for.
    /// <para>
    /// Stated as the invariant rather than as ten literals so a profile catalogued later is covered the moment
    /// it ships — the same reason <c>ProfileMessageTypePinTests</c> ranges over <c>Known</c>. The division is
    /// exactly the one the catalogue already draws: a profile with <c>MessageTypes</c> owns transactions, and a
    /// transaction is defined over a version; the ITI and PCD common layers constrain the MSH of whatever they
    /// are layered under and rule no transaction in or out, so a version for them would be a claim about
    /// nothing. One independent literal is kept alongside so the rule is not purely structural.
    /// </para>
    /// </remarks>
    [Fact]
    public void EveryProfileWithTransactionsStatesTheVersionTheyAreDefinedOver()
    {
        string[] missing =
        [
            .. IheProfileCatalogue.Known
                .Where(p => p.MessageTypes is { Count: > 0 } && p.DefinedOverVersion is null)
                .Select(p => p.Id)
                .Order(StringComparer.Ordinal),
        ];
        Assert.True(missing.Length == 0, $"transactions with no version: {string.Join(", ", missing)}");

        string[] spurious =
        [
            .. IheProfileCatalogue.Known
                .Where(p => p.MessageTypes is null or { Count: 0 } && p.DefinedOverVersion is not null)
                .Select(p => p.Id)
                .Order(StringComparer.Ordinal),
        ];
        Assert.True(spurious.Length == 0, $"layers claiming a version: {string.Join(", ", spurious)}");

        // DEV TF-2 §3.1.4.1.1 — [PCD-01] is an HL7 v2.6 transaction.
        Assert.Equal(Hl7Version.V26, IheProfileCatalogue.Known.Single(p => p.Id == "pcd-dec").DefinedOverVersion);
    }

    [Fact]
    public void TheContentModuleCatalogueListsOnlyImplementedModules()
    {
        Assert.NotNull(IheContentModuleCatalogue.Find("wcm"));
        Assert.Null(IheContentModuleCatalogue.Find("not-a-module"));

        IheContentModuleInfo wcm = Assert.Single(IheContentModuleCatalogue.Known);
        // The revision records its publication status: WCM is Trial Implementation, unlike the Final Text the
        // profiles are sourced from, and flattening that away would overstate how settled it is.
        Assert.Equal("WCM Rev 1.3 (Trial Implementation)", wcm.TfRevision);

        // The reason content modules are catalogued apart from profiles: one module, two host profiles. Until ACM
        // landed this list had a single entry, so "reusable across profiles" was a claim with no instance.
        Assert.Equal(["pcd-dec", "pcd-acm"], wcm.AppliesWithin);
    }

    [Fact]
    public void AContentModuleIsInForceOnlyWhenAnAppliedProfileEnablesIt()
    {
        // A module is enabled *within* a profile rather than alongside one, which is what lets the same module be
        // reused across profiles — the reason content modules are catalogued separately in the first place.
        Hl7Standard withModule = new(Hl7Version.V26, [
            new AppliedProfile(IheProfileCatalogue.PcdDec, ContentModules: [IheContentModuleCatalogue.Wcm]),
        ]);
        Assert.True(withModule.AppliesModule(IheContentModuleCatalogue.Wcm));

        Hl7Standard withoutModule = new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdDec)]);
        Assert.False(withoutModule.AppliesModule(IheContentModuleCatalogue.Wcm));

        // Carrying the id is not enough: the profile has to be one the module is published for. The PCD common
        // layer is not, so ticking WCM against it enables nothing — the catalogue's AppliesWithin is what
        // decides, not the caller's payload.
        Hl7Standard onANonHost = new(Hl7Version.V26, [
            new AppliedProfile(IheProfileCatalogue.PcdCommon, ContentModules: [IheContentModuleCatalogue.Wcm]),
        ]);
        Assert.False(onANonHost.AppliesModule(IheContentModuleCatalogue.Wcm));

        // And an id no module answers to enables nothing either, so a typo cannot quietly turn rules on.
        Hl7Standard withAnUnknownModule = new(Hl7Version.V26, [
            new AppliedProfile(IheProfileCatalogue.PcdDec, ContentModules: ["not-a-module"]),
        ]);
        Assert.False(withAnUnknownModule.AppliesModule("not-a-module"));
    }

    [Fact]
    public void ASourcedProfilePinsTheFrameworkRevisionItWasReadFrom()
    {
        // Technical Frameworks are revised, so a sourced profile that did not record which revision it read is
        // an incomplete claim. PCD is the first profile whose source carries one.
        IheProfileInfo pcd = IheProfileCatalogue.Known.Single(p => p.Id == "pcd-common");
        Assert.Equal("DEV TF-2 Rev 10.0", pcd.TfRevision);
    }

    [Fact]
    public void VersionWireValueIsTheMsh12String()
        => Assert.Equal("2.6", Hl7Standard.Default.VersionWireValue);

    [Theory]
    // "2.5.1", not "2.5": the embedded tables, the cited sections and the validator's behaviour are all the
    // errata edition's, so MSH-12 says so.
    [InlineData(Hl7Version.V251, "2.5.1")]
    [InlineData(Hl7Version.V26, "2.6")]
    public void EveryVersionHasAnMsh12WireValue(Hl7Version version, string expected)
    {
        // The wire-value switch falls through to a throw, so a version added to the enum without one compiles
        // cleanly and only fails when a message is generated. This covers every member so that can't happen.
        // Both spellings are asserted: the rule families read the version's own extension, handed the version
        // alone, and the standard reads the same one — so the two cannot drift.
        Assert.Equal(expected, version.WireValue());
        Assert.Equal(expected, new Hl7Standard(version, []).VersionWireValue);
    }

    [Fact]
    public void AVersionWithNoWireValueThrowsNamingIt()
    {
        // Throwing is the point: an empty MSH-12, or a finding naming no edition, reads as "not stated" rather than
        // as the missing mapping it is. The message names the member, so the one to add is obvious.
        NotSupportedException thrown = Assert.Throws<NotSupportedException>(() => ((Hl7Version)99).WireValue());
        Assert.Contains("99", thrown.Message, StringComparison.Ordinal);
    }
    [Fact]
    public void EveryDeclaredVersionIsCoveredByTheWireValueSwitch()
    {
        // Guards the theory above from silently going stale: a new enum member must be given a wire value, not
        // just added to the list of versions the UI offers.
        foreach (Hl7Version version in Enum.GetValues<Hl7Version>())
        {
            Assert.False(string.IsNullOrEmpty(new Hl7Standard(version, []).VersionWireValue));
        }
    }

    [Fact]
    public void ValidatorDefaultsToTheBaselineStandard()
        => Assert.Equal(Hl7Standard.Default, new Hl7Validator().Standard);

    [Fact]
    public void ValidatorCarriesTheStandardItWasGiven()
    {
        Hl7Standard baseOnly = new(Hl7Version.V251, []);
        Assert.Equal(baseOnly, new Hl7Validator(baseOnly).Standard);
    }

    #endregion
}
