namespace SynapticLens.Hl7.Core.Models;

/// <summary>
/// Metadata for one IHE content module SynapticLens implements.
/// </summary>
/// <param name="Id">Stable catalogue id, carried on the wire by <see cref="AppliedProfile.ContentModules"/>.</param>
/// <param name="DisplayName">Human-readable name, for the settings UI.</param>
/// <param name="TfRevision">
/// The supplement revision this build's constraints were sourced from, including its publication status —
/// a module taken from Trial Implementation text is on less settled ground than one from Final Text, and the
/// distinction is worth carrying rather than flattening.
/// </param>
/// <param name="AppliesWithin">
/// The profiles the module may be enabled within. A content module is not a conformance target on its own: it
/// constrains content inside a transaction, so enabling it without a host profile means nothing.
/// </param>
public sealed record IheContentModuleInfo(
    string Id,
    string DisplayName,
    string TfRevision,
    IReadOnlyList<string> AppliesWithin);

/// <summary>
/// The IHE content modules SynapticLens implements. Catalogued separately from <see cref="IheProfileCatalogue"/>
/// because a content module is <em>reusable across</em> profiles rather than owned by one — WCM applies within DEC
/// and ACM alike — which is why the applied set carries them per profile instead of nesting them under it.
/// </summary>
public static class IheContentModuleCatalogue
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// The Waveform Content Module: the field requirements for observations inside a waveform observation group,
    /// identified by the universal service id in OBR-4.
    /// </summary>
    public const string Wcm = "wcm";

    /// <summary>
    /// Every implemented content module.
    /// </summary>
    public static IReadOnlyList<IheContentModuleInfo> Known { get; } =
    [
        // "WCM is an option which can be used in conjunction with the PCD-01 and PCD-04 transactions" — so the
        // module genuinely spans DEC and ACM rather than belonging to either.
        new(Wcm, "IHE PCD WCM — Waveform Content Module", "WCM Rev 1.3 (Trial Implementation)",
            [IheProfileCatalogue.PcdDec, IheProfileCatalogue.PcdAcm]),
    ];

    /// <summary>
    /// The catalogued module with this id, or null when none answers to it.
    /// </summary>
    /// <remarks>
    /// The only lookup, deliberately. An <c>IsKnown</c> stood beside this and was called by nothing but its own
    /// test — one half of the boundary hole that <see cref="Hl7Standard.TargetWarnings"/> closed — and every
    /// caller that needs to know whether a module is known also needs its <see cref="IheContentModuleInfo"/> to
    /// find out where it may be applied. Deleting it rather than leaving it unused is the stronger guarantee:
    /// there is now no way to ask the cheaper question and forget the second half of it.
    /// </remarks>
    public static IheContentModuleInfo? Find(string moduleId)
        => Known.FirstOrDefault(m => string.Equals(m.Id, moduleId, StringComparison.Ordinal));

    #endregion
}
