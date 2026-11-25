using System.Text.Json.Serialization;

namespace SynapticLens.Hl7.Core.Models;

/// <summary>
/// The HL7 v2.x message-standard version SynapticLens validates and generates against. <see cref="V26"/> is the
/// default, being the version the IHE PCD device profiles (DEC and ACM) are built on; the enum is the extension
/// point for further versions, each added with its sourced differences.
/// Names are compact and dotless (CA1707): the human version string is <see cref="Hl7Standard.VersionWireValue"/>.
/// <para>
/// Each member names the document this build actually holds. <see cref="V251"/> was called <c>V25</c> until the
/// field tables were imported: what is embedded, cited and validated against is the v2.5.1 errata edition, and a
/// member claiming plain v2.5 would have served one document's data under another's name — the mistake that
/// invalidated a length rule built on v2.5.1 tables under a v2.6 target.
/// </para>
/// </summary>
public enum Hl7Version
{
    /// <summary>
    /// HL7 v2.5.1 — the 2007 errata edition of v2.5, and the document this build embeds. MSH-7 is the composite
    /// <c>TS</c> here, and MSH runs to 21 fields.
    /// </summary>
    V251,

    /// <summary>
    /// HL7 v2.6. Retypes MSH-7 from the composite TS to a plain DTM and extends MSH to 25 fields.
    /// </summary>
    V26,
}

/// <summary>
/// The MSH-12 wire value each <see cref="Hl7Version"/> is written as.
/// </summary>
/// <remarks>
/// On the version rather than on <see cref="Hl7Standard"/>, so that a rule needing only the edition — to look up
/// its tables and to name it in a finding — can be handed the version alone, without the applied profiles the
/// standard also carries. <see cref="Hl7Standard.VersionWireValue"/> reads it from here.
/// </remarks>
public static class Hl7VersionWireValues
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// The MSH-12 version id for <paramref name="version"/>, e.g. <c>"2.6"</c>.
    /// </summary>
    /// <remarks>
    /// Throws rather than falling back on an empty string: a member added to the enum and forgotten here would
    /// otherwise stamp messages with no version and name no edition in a finding.
    /// </remarks>
    /// <param name="version">The HL7 version to encode.</param>
    /// <returns>The MSH-12 wire value.</returns>
    /// <exception cref="NotSupportedException">The member has no wire value mapped.</exception>
    public static string WireValue(this Hl7Version version)
        => version switch
        {
            Hl7Version.V251 => "2.5.1",
            Hl7Version.V26 => "2.6",
            _ => throw new NotSupportedException($"No wire value for HL7 version {version}."),
        };

    #endregion
}

/// <summary>
/// The IHE domain a conformance profile belongs to: the cross-cutting IT Infrastructure common constraints, or
/// the Patient Care Device (PCD, since renamed Devices/DEV) device profiles.
/// </summary>
public enum IheDomain
{
    /// <summary>
    /// IHE IT Infrastructure — the common message constraints (App C) layered over base HL7.
    /// </summary>
    IheIti,

    /// <summary>
    /// IHE Patient Care Device / Devices — the device integration profiles (DEC, ACM, …).
    /// </summary>
    IhePcd,
}

/// <summary>
/// One IHE conformance profile applied to a message set: the catalogue <paramref name="ProfileId"/>, the IHE
/// Technical Framework <paramref name="TfRevision"/> its constraints are taken from, and any reusable content
/// modules (e.g. WCM) enabled within it. <paramref name="TfRevision"/> and <paramref name="ContentModules"/> are
/// populated as each profile's constraints are sourced; the only profile implemented today is the ITI common
/// layer (<see cref="IheProfileCatalogue.ItiCommon"/>), which pins neither.
/// </summary>
/// <param name="ProfileId">The applied profile's catalogue id (see <see cref="IheProfileCatalogue"/>).</param>
/// <param name="TfRevision">The IHE TF revision the profile's constraints come from, or null if not pinned.</param>
/// <param name="ContentModules">Ids of reusable content modules enabled within the profile, or null/empty.</param>
public sealed record AppliedProfile(
    string ProfileId,
    string? TfRevision = null,
    IReadOnlyList<string>? ContentModules = null);

/// <summary>
/// The ways a conformance target can name something this build cannot honour.
/// </summary>
public enum TargetWarningKind
{
    /// <summary>
    /// A profile id <see cref="IheProfileCatalogue"/> does not answer to, so none of its constraints applied.
    /// </summary>
    UnknownProfile,

    /// <summary>
    /// A content module id <see cref="IheContentModuleCatalogue"/> does not answer to, so it enabled nothing.
    /// </summary>
    UnknownContentModule,

    /// <summary>
    /// A real content module carried on a profile outside its <see cref="IheContentModuleInfo.AppliesWithin"/>.
    /// </summary>
    ModuleNotHostedByProfile,

    /// <summary>
    /// A profile applied over an HL7 version other than the one its transactions are defined over.
    /// </summary>
    /// <remarks>
    /// Unlike the three above, nothing here is unknown to the build: every rule the profile states was applied,
    /// and the verdict is a real one. What is wrong is the <em>claim</em> — IHE states each transaction's base
    /// version inside its own HL7 Conformance Statement and then documents its deviations from it, so the
    /// version is part of the profile's definition rather than a parameter, and a target naming another
    /// contradicts the profile's own text. Reported rather than refused for the reason on
    /// <see cref="TargetWarning"/>: it is the target that is incoherent, not the messages.
    /// </remarks>
    ProfileNotDefinedOverVersion,
}

/// <summary>
/// One part of a conformance target that could not be honoured, and was therefore not checked.
/// </summary>
/// <remarks>
/// A request-level fact, deliberately not a <see cref="ValidationResult"/>: those carry a message index, and "the
/// target named a profile we do not implement" belongs to no message in the set — attaching it to the first, or
/// repeating it per message, would misrepresent it either way. Nor is it a reason to refuse the request, which
/// would gate the target rather than anything wrong with the messages. The batch completes and this rides back
/// with it, the same channel a substitution path naming an absent segment already uses.
/// <para>
/// It carries no prose. The sentence is composed by whoever renders it, so it can be composed in the reader's
/// language — an English <c>Detail</c> string built here would either be shown untranslated or go unread.
/// </para>
/// </remarks>
/// <param name="Kind">Which way the target could not be honoured.</param>
/// <param name="Subject">The id that was not honoured — a profile id, or a content module id.</param>
/// <param name="WithinProfile">
/// For a module warning, the applied profile that carried the id; null for a profile warning. Several applied
/// profiles may each carry modules, so naming the host is what makes the warning actionable.
/// </param>
/// <param name="RequiredVersion">
/// For <see cref="TargetWarningKind.ProfileNotDefinedOverVersion"/>, the HL7 version the profile <em>is</em>
/// defined over; null for every other kind. The actionable fact is which version the profile needs rather than
/// merely that this one is wrong, and carrying the enum keeps the prose rule intact — the renderer already
/// labels each version for the target picker, so it composes the sentence from the same source and the two
/// cannot disagree about what to call a version.
/// </param>
public sealed record TargetWarning(
    TargetWarningKind Kind,
    string Subject,
    string? WithinProfile = null,
    Hl7Version? RequiredVersion = null);

/// <summary>
/// The conformance target SynapticLens validates and generates against: a base HL7 version plus the set of IHE
/// profiles applied on top of it. This replaces the earlier on/off IHE boolean — IHE conformance is versioned
/// Technical Framework revisions and named integration profiles (each with reusable content modules), not a
/// switch. The only profile implemented today is the ITI common layer; PCD device profiles (DEC, ACM) and content
/// modules (WCM) are added, with sourced constraints, in their own increments.
/// </summary>
/// <param name="Version">The base HL7 v2.x version.</param>
/// <param name="Profiles">The IHE profiles applied on top of the base version.</param>
public sealed record Hl7Standard(Hl7Version Version, IReadOnlyList<AppliedProfile> Profiles)
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// The default conformance target: IHE PCD DEC over HL7 v2.6, which also applies the PCD common layer DEC is
    /// built on. DEC because the toolbox exists for the IHE PCD device profiles and DEC (PCD-01) is the transaction
    /// the primary use case sends — v2.6 follows, being the version DEC is defined over.
    /// </summary>
    /// <remarks>
    /// The renderer's <c>DEFAULT_HL7_STANDARD</c> and the Electron seed state the same target; this one is the
    /// fallback for a request naming none. Under it the PCD common layer requires MSH-15 and MSH-16, so traffic
    /// using original-mode acknowledgement is reported as non-conformant by default — the device profiles'
    /// position, not an accident of the default.
    /// </remarks>
    public static Hl7Standard Default { get; } =
        new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdDec)]);

    /// <summary>
    /// Whether the profile with the given catalogue id is applied to this target — directly, or because an
    /// applied profile is built on it. Applying DEC therefore also applies the PCD common layer DEC is defined
    /// over, so every rule keyed off <c>Applies</c> inherits the foundation without each caller remembering to.
    /// </summary>
    public bool Applies(string profileId)
        => Profiles.Any(p => IheProfileCatalogue.WithRequired(p.ProfileId)
            .Contains(profileId, StringComparer.Ordinal));

    /// <summary>
    /// Whether any applied profile enables the content module with the given catalogue id. The mirror of
    /// <see cref="Applies"/> for modules, so a rule keys off a module the same way it keys off a profile — and,
    /// because modules are enabled per profile, a module is in force as soon as one host profile enables it.
    /// </summary>
    /// <remarks>
    /// <b>Host profile</b> is the operative word: a module tightens the profiles it is published as an option
    /// for, so carrying its id on a profile outside <see cref="IheContentModuleInfo.AppliesWithin"/> enables
    /// nothing. The catalogue decides that, not the caller's payload — which matters because nothing validates
    /// an <see cref="AppliedProfile"/> at the boundary today, so an unhostable pairing reaches here intact.
    /// <c>StandardPicker</c> already filters the same way, and this is what stops the two disagreeing.
    /// <para>
    /// An id no module answers to enables nothing either, since the lookup finds none — so a typo cannot
    /// quietly turn rules on.
    /// </para>
    /// </remarks>
    public bool AppliesModule(string moduleId)
        => IheContentModuleCatalogue.Find(moduleId) is IheContentModuleInfo module
            && Profiles.Any(p => p.ContentModules?.Contains(moduleId, StringComparer.Ordinal) == true
                && module.AppliesWithin.Contains(p.ProfileId, StringComparer.Ordinal));

    /// <summary>
    /// The parts of this target the build cannot honour, empty when it can honour all of them.
    /// </summary>
    /// <remarks>
    /// Everything on the wire here is a caller-supplied string, and until this existed nothing compared either
    /// kind of id against its catalogue: <c>IsKnown</c> was written on both and called by neither, so a target
    /// naming <c>pcd-xyz</c> validated cleanly and said nothing about having checked less than it was asked to.
    /// Two ordinary paths lead there — the target is persisted in the settings file, so an id outlives the build
    /// that knew it, and the renderer's profile list is a hand-maintained mirror of the catalogue.
    /// <para>
    /// A method rather than a property: the target is a <em>request</em> object that several responses echo, and
    /// a property would serialize this into every one of them.
    /// </para>
    /// <para>
    /// Nothing here changes a verdict, and that is the point — an unhonoured id already turned no rule on or off,
    /// so the defect was the silence alone. <c>TargetWarningsTests</c> pins that the findings are untouched.
    /// </para>
    /// <para>
    /// <b>One kind is not about an unknown id at all.</b>
    /// <see cref="TargetWarningKind.ProfileNotDefinedOverVersion"/> fires on a target this build understands
    /// completely and applies in full: every rule the profile states runs, and the verdict is real. What it
    /// reports is that the *claim* is incoherent, because the profile's transactions are defined over a
    /// different HL7 version. It rides this channel rather than becoming a finding for the same reason the
    /// others do — no message in the set is responsible for it.
    /// </para>
    /// </remarks>
    public IReadOnlyList<TargetWarning> TargetWarnings()
    {
        List<TargetWarning> warnings = [];
        foreach (AppliedProfile applied in Profiles)
        {
            if (IheProfileCatalogue.Find(applied.ProfileId) is not IheProfileInfo profile)
            {
                // One cause, one warning. Every module under a profile the catalogue cannot find is unhostable
                // by construction, so also listing them would make the report's length depend on how many were
                // ticked and would point at the modules rather than at the profile, which is the thing to fix.
                warnings.Add(new TargetWarning(TargetWarningKind.UnknownProfile, applied.ProfileId));
                continue;
            }

            // A layer that constrains no transaction of its own states no version, and is applicable over any of
            // them — so the comparison is only made where the profile actually claims one.
            if (profile.DefinedOverVersion is Hl7Version defined && defined != Version)
            {
                warnings.Add(new TargetWarning(
                    TargetWarningKind.ProfileNotDefinedOverVersion,
                    applied.ProfileId,
                    RequiredVersion: defined));
            }

            foreach (string moduleId in applied.ContentModules ?? [])
            {
                if (IheContentModuleCatalogue.Find(moduleId) is not IheContentModuleInfo module)
                {
                    warnings.Add(
                        new TargetWarning(TargetWarningKind.UnknownContentModule, moduleId, applied.ProfileId));
                }
                else if (!module.AppliesWithin.Contains(applied.ProfileId, StringComparer.Ordinal))
                {
                    warnings.Add(
                        new TargetWarning(
                            TargetWarningKind.ModuleNotHostedByProfile, moduleId, applied.ProfileId));
                }
            }
        }

        return warnings;
    }

    /// <summary>
    /// The MSH-12 (version id) wire value for <see cref="Version"/>, e.g. <c>"2.5"</c>. Internal helper, not part
    /// of the JSON contract — the wire carries the <see cref="Version"/> enum, not this derived string.
    /// </summary>
    [JsonIgnore]
    public string VersionWireValue
        => Version.WireValue();

    #endregion
}
