using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api.Endpoints;

/// <summary>
/// One IHE profile as a client reads it: everything needed to offer it as a conformance target, and no prose.
/// </summary>
/// <remarks>
/// The lists arrive empty rather than null where the catalogue holds null. The distinction is load-bearing
/// <em>inside</em> the validator — a transaction profile with an empty <see cref="MessageTypes"/> would admit no
/// message at all, while null means the layer rules none in or out — but no client can act on it, and
/// <c>CatalogueRecordsWhatWasSourcedTests</c> pins that transactions and message types are null together, so
/// "names no transaction" survives the flattening as "both are empty".
/// </remarks>
/// <param name="Id">Stable catalogue id, the same string <c>AppliedProfile.ProfileId</c> carries.</param>
/// <param name="Domain">The IHE domain the profile belongs to.</param>
/// <param name="Requires">
/// The profiles this one is defined on top of, whose constraints therefore also apply. A client showing an
/// applied target has to expand this closure or it will report a weaker target than the one it sends.
/// </param>
/// <param name="Transactions">The IHE transactions the profile defines, empty for a common layer.</param>
/// <param name="MessageTypes">The fully qualified MSH-9 values those transactions carry, empty for a layer.</param>
/// <param name="DefinedOverVersion">
/// The HL7 version the profile's transactions are defined over, or null where the profile claims none and is
/// therefore applicable over any of them.
/// </param>
/// <param name="TfRevision">The Technical Framework revision the constraints were sourced from, or null.</param>
public sealed record CataloguedProfile(
    string Id,
    IheDomain Domain,
    IReadOnlyList<string> Requires,
    IReadOnlyList<string> Transactions,
    IReadOnlyList<string> MessageTypes,
    Hl7Version? DefinedOverVersion,
    string? TfRevision);

/// <summary>
/// One IHE content module as a client reads it.
/// </summary>
/// <param name="Id">Stable catalogue id, the same string <c>AppliedProfile.ContentModules</c> carries.</param>
/// <param name="AppliesWithin">
/// The profiles the module may be enabled within. A module is not a target on its own, so a client offers it
/// only once one of these is applied.
/// </param>
/// <param name="TfRevision">The supplement revision the constraints were sourced from, with its status.</param>
public sealed record CataloguedContentModule(
    string Id,
    IReadOnlyList<string> AppliesWithin,
    string TfRevision);

/// <summary>
/// The conformance vocabulary this build implements: every profile that can be applied to a target, and every
/// content module that can be enabled within one.
/// </summary>
/// <remarks>
/// Served rather than mirrored in the renderer, for the reason <c>POST /api/generate/message-types</c> is: a
/// second enumeration of the catalogue in the frontend is a second claim about what the tool supports, and it is
/// free to drift in the direction that offers a target the validator does not implement.
/// <para>
/// It carries no display name and no description, deliberately. Prose composed here is prose that can only ever
/// be English, so the renderer names a profile from its own <c>validation</c> catalogue keyed by
/// <see cref="CataloguedProfile.Id"/> — the same division <c>TargetWarning</c> makes in carrying a kind rather
/// than a sentence. <c>ProfileCatalogueEndpointTests</c> pins the served property set so a prose field cannot be
/// added without the decision being made again.
/// </para>
/// </remarks>
/// <param name="Profiles">Every implemented profile.</param>
/// <param name="ContentModules">Every implemented content module.</param>
public sealed record ProfileCatalogueResponse(
    IReadOnlyList<CataloguedProfile> Profiles,
    IReadOnlyList<CataloguedContentModule> ContentModules);
