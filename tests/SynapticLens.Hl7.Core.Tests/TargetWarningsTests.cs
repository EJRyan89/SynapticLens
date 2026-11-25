using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// A conformance target says what could not be honoured, rather than dropping it in silence.
/// </summary>
/// <remarks>
/// Nothing checked an <c>AppliedProfile</c> against the catalogues: both <c>IsKnown</c> methods existed and had no
/// production caller between them, so a target naming a profile this build does not implement produced a clean
/// verdict that had quietly checked less than it was asked to. The two arrival paths are ordinary — the target is
/// persisted in <c>settings.json</c> and so survives a build that drops an id, and the renderer's profile list is
/// a hand-maintained mirror of the catalogue that is free to drift from it.
/// <para>
/// A unit suite rather than the conformance suite: no external document states that we should warn here, and no
/// certifier would test it. The rule that decides is on <c>RequirementSource</c>, and the precedent is
/// <c>AnalysisTargetTests</c> — the same family of defect, a target not honoured as asked.
/// </para>
/// </remarks>
public class TargetWarningsTests
{
    #region Non-Public Data Members

    private const string UnknownProfileId = "pcd-not-a-profile";
    private const string UnknownModuleId = "not-a-module";

    #endregion

    #region Non-Public Properties/Methods

    private static Hl7Standard TargetOf(params AppliedProfile[] profiles)
        => new(Hl7Version.V26, profiles);

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// The whole point: a target the build can honour in full says nothing.
    /// </summary>
    [Fact]
    public void ATargetTheBuildImplementsInFullRaisesNothing()
    {
        Assert.Empty(Hl7Standard.Default.TargetWarnings());
        Assert.Empty(TargetOf().TargetWarnings());
        Assert.Empty(
            TargetOf(new AppliedProfile(
                IheProfileCatalogue.PcdDec, ContentModules: [IheContentModuleCatalogue.Wcm]))
                .TargetWarnings());
    }

    [Fact]
    public void AProfileTheCatalogueDoesNotKnowIsReported()
    {
        TargetWarning warning = Assert.Single(
            TargetOf(new AppliedProfile(UnknownProfileId)).TargetWarnings());

        Assert.Equal(TargetWarningKind.UnknownProfile, warning.Kind);
        Assert.Equal(UnknownProfileId, warning.Subject);
        Assert.Null(warning.WithinProfile);
    }

    [Fact]
    public void AContentModuleTheCatalogueDoesNotKnowIsReported()
    {
        TargetWarning warning = Assert.Single(
            TargetOf(new AppliedProfile(IheProfileCatalogue.PcdDec, ContentModules: [UnknownModuleId]))
                .TargetWarnings());

        Assert.Equal(TargetWarningKind.UnknownContentModule, warning.Kind);
        Assert.Equal(UnknownModuleId, warning.Subject);
        // Named so the reader knows which of several applied profiles carried the id.
        Assert.Equal(IheProfileCatalogue.PcdDec, warning.WithinProfile);
    }

    /// <summary>
    /// A real module on a profile that does not host it: enabled nothing, and until now said nothing.
    /// </summary>
    /// <remarks>
    /// WCM is published as an option on DEC and ACM, so carrying it on the PCD common layer turns on no rule.
    /// <c>StandardPicker</c> filters that pairing out, which means a request carrying one did not come from the
    /// UI — all the more reason to answer it rather than absorb it.
    /// </remarks>
    [Fact]
    public void AContentModuleOnAProfileThatDoesNotHostItIsReported()
    {
        TargetWarning warning = Assert.Single(
            TargetOf(new AppliedProfile(
                IheProfileCatalogue.PcdCommon, ContentModules: [IheContentModuleCatalogue.Wcm]))
                .TargetWarnings());

        Assert.Equal(TargetWarningKind.ModuleNotHostedByProfile, warning.Kind);
        Assert.Equal(IheContentModuleCatalogue.Wcm, warning.Subject);
        Assert.Equal(IheProfileCatalogue.PcdCommon, warning.WithinProfile);
    }

    /// <summary>
    /// An unknown profile's modules are not also reported: one cause, one warning.
    /// </summary>
    /// <remarks>
    /// Every module on a profile the catalogue cannot find is unhostable by construction, so reporting them too
    /// would turn one mistake into a list whose length depends on how many modules were ticked — and would point
    /// at the modules rather than at the profile, which is the thing to fix.
    /// </remarks>
    [Fact]
    public void ModulesUnderAnUnknownProfileAreNotReportedSeparately()
    {
        TargetWarning warning = Assert.Single(
            TargetOf(new AppliedProfile(UnknownProfileId, ContentModules: [IheContentModuleCatalogue.Wcm]))
                .TargetWarnings());

        Assert.Equal(TargetWarningKind.UnknownProfile, warning.Kind);
    }

    [Fact]
    public void EveryUnhonouredPartOfATargetIsReported()
    {
        IReadOnlyList<TargetWarning> warnings = TargetOf(
            new AppliedProfile(UnknownProfileId),
            new AppliedProfile(IheProfileCatalogue.PcdAcm, ContentModules: [UnknownModuleId]),
            new AppliedProfile(
                IheProfileCatalogue.ItiCommon, ContentModules: [IheContentModuleCatalogue.Wcm]))
            .TargetWarnings();

        Assert.Equal(
            [
                TargetWarningKind.UnknownProfile,
                TargetWarningKind.UnknownContentModule,
                TargetWarningKind.ModuleNotHostedByProfile,
            ],
            warnings.Select(w => w.Kind));
    }

    /// <summary>
    /// A profile claimed over an HL7 version it is not defined over is reported, naming the version it needs.
    /// </summary>
    /// <remarks>
    /// The incoherent claim this was silent about for longest: DEC's transaction is defined over v2.6 (DEV TF-2
    /// §3.1.4.1.1), so applying it to a v2.5 target is a conformance claim the profile's own text contradicts —
    /// and the validator, having no profile/version rule, reported a full clean verdict for it.
    /// <para>
    /// The version rides on the warning rather than being left for the reader to look up, because the actionable
    /// fact is which version the profile <em>needs</em>, not merely that the target is wrong. It is the enum
    /// rather than prose, for the reason the whole record carries no prose: the renderer already has a label for
    /// each version and can compose the sentence in the reader's language.
    /// </para>
    /// </remarks>
    [Fact]
    public void AProfileAppliedOverAVersionItIsNotDefinedOverIsReported()
    {
        Hl7Standard overV25 = new(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.PcdDec)]);

        TargetWarning warning = Assert.Single(overV25.TargetWarnings());
        Assert.Equal(TargetWarningKind.ProfileNotDefinedOverVersion, warning.Kind);
        Assert.Equal(IheProfileCatalogue.PcdDec, warning.Subject);
        Assert.Equal(Hl7Version.V26, warning.RequiredVersion);
        Assert.Null(warning.WithinProfile);

        // The same profile over the version it *is* defined over says nothing — otherwise the rule would fire
        // on every DEC target there is, which no assertion above would catch.
        Assert.Empty(TargetOf(new AppliedProfile(IheProfileCatalogue.PcdDec)).TargetWarnings());
    }

    /// <summary>
    /// A layer that states no version of its own is applicable over any of them.
    /// </summary>
    /// <remarks>
    /// The two common layers constrain the MSH of whatever message they are layered under and rule no
    /// transaction in or out, so they carry no <c>DefinedOverVersion</c> and must not be reported at any version.
    /// Worth asserting because the natural implementation — comparing the field against the target — treats a
    /// null as a mismatch and would warn on the default target, which every other test here would still pass.
    /// </remarks>
    [Fact]
    public void ALayerThatStatesNoVersionIsHonouredOverEveryVersion()
    {
        Assert.Empty(
            new Hl7Standard(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.ItiCommon)]).TargetWarnings());
        Assert.Empty(
            new Hl7Standard(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.PcdCommon)]).TargetWarnings());
    }

    /// <summary>
    /// The load-bearing one: warning is <em>all</em> this does. The batch completes and the verdict is identical.
    /// </summary>
    /// <remarks>
    /// This is what makes the reporting honest rather than a behaviour change wearing a warning's clothes. An
    /// unknown id already turned no rule on or off — <c>Applies</c> matches it against itself and nothing keys
    /// off it — so the defect was only ever the silence, and closing it must not move a single finding.
    /// </remarks>
    [Fact]
    public void AnUnhonouredTargetChangesNoVerdict()
    {
        // MSH-3..6 empty: optional under base v2.5, required once the IHE ITI common layer applies. So this
        // message is sensitive to the target, and a target that quietly gained or lost a profile would show here.
        const string RoutingLessAdt =
            "MSH|^~\\&|||||20240101120000||ADT^A01|MSG1|P|2.5\rEVN|A01|20240101120000\rPID|1||PATID\rPV1|1|I";
        Hl7Parser parser = new();
        IReadOnlyList<ParsedMessage> messages = parser.ParseFile(RoutingLessAdt);

        Hl7Standard honoured = TargetOf(new AppliedProfile(IheProfileCatalogue.ItiCommon));
        Hl7Standard withAnUnknownId = TargetOf(
            new AppliedProfile(IheProfileCatalogue.ItiCommon), new AppliedProfile(UnknownProfileId));

        IReadOnlyList<ValidationResult> before = new Hl7Validator(honoured).Validate(messages);
        IReadOnlyList<ValidationResult> after = new Hl7Validator(withAnUnknownId).Validate(messages);

        Assert.NotEmpty(before);
        Assert.Equal(before, after);
        Assert.Single(withAnUnknownId.TargetWarnings());
    }

    #endregion
}
