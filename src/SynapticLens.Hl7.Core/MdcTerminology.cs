using System.Collections.Frozen;
using System.Text.Json.Serialization;

namespace SynapticLens.Hl7.Core;

/// <summary>
/// Where a term sits in the nomenclature's lifecycle. Anything outside <see cref="Published"/> is still a real
/// term — it is recognised, just not current — which is why lookups return it rather than reporting the code
/// unknown.
/// </summary>
public enum MdcTermStatus
{
    /// <summary>
    /// Current and usable.
    /// </summary>
    Published,

    /// <summary>
    /// Superseded but still recognised.
    /// </summary>
    Deprecated,

    /// <summary>
    /// Removed from the nomenclature, or never accepted into it.
    /// </summary>
    Retired,

    /// <summary>
    /// Proposed or provisional — recognised, but not yet settled.
    /// </summary>
    Provisional,
}

/// <summary>
/// One ISO/IEEE 11073 nomenclature term.
/// </summary>
/// <param name="Code">The context-free numeric code, as it appears in the first component of a coded field.</param>
/// <param name="RefIds">
/// Every reference identifier the nomenclature publishes for this code, e.g. <c>MDC_PULS_OXIM_SAT_O2</c>, as the
/// second component. Usually one, but 6,703 codes carry several — a synonym or a renaming — and all of them are
/// correct, so a message naming any of them names this term.
/// </param>
/// <param name="Status">The term's lifecycle status, grouped into the distinctions that change a verdict.</param>
/// <param name="RawStatus">
/// The status exactly as the nomenclature publishes it, e.g. <c>Rejected</c> or <c>Withdrawn (Pending Ballot)</c>.
/// <para>
/// Kept beside the grouped <paramref name="Status"/> so a finding can quote the publisher instead of
/// paraphrasing it. The paraphrase was wrong twice over: it called a <em>rejected</em> term — one never accepted
/// rather than removed — withdrawn, and it stated the withdrawal of the 86 terms marked pending a ballot as
/// settled fact. Reporting the publisher's own word removes the judgement rather than trying to improve it.
/// </para>
/// </param>
/// <param name="Units">
/// The codes of the units the nomenclature lists for this term, or null where it states none — and also where it
/// states them in a form that names no MDC term, since a partial list would reject units it does in fact allow.
/// </param>
/// <param name="EnumValues">
/// The codes of the values this term admits, for the terms the nomenclature enumerates — an alert indication is
/// one of none/visual/audio/haptic, and nothing else. Null where it enumerates nothing, which is the common case.
/// </param>
/// <param name="BodySites">
/// The codes of the sites this metric may be measured at — a pulse oximetry rate at a finger, an earlobe, a toe.
/// Null where the nomenclature lists none, which is all but 158 terms.
/// <para>
/// Sites the nomenclature *pairs with* the metric, not sites it mandates, which is why the rule reading this is a
/// Warning. The publisher states the list twice and the importer keeps its resolved form; see the provenance file.
/// </para>
/// </param>
/// <param name="Ucum">
/// How this term is spelled in UCUM, for the terms that <em>are</em> units — 443 of them — and null for
/// everything else, which is almost all of them.
/// <para>
/// A set rather than one string, because the nomenclature publishes several acceptable spellings for 111 units:
/// a beat per minute is <c>{beat}/min</c>, <c>{beats}/min</c>, <c>1/min</c> and <c>/min</c>, all correct. Anything
/// reading this must accept any member rather than the first.
/// </para>
/// </param>
public sealed record MdcTerm(
    int Code,
    IReadOnlyList<string> RefIds,
    MdcTermStatus Status,
    string RawStatus,
    IReadOnlySet<int>? Units,
    IReadOnlySet<int>? EnumValues,
    IReadOnlySet<int>? BodySites,
    IReadOnlySet<string>? Ucum);

/// <summary>
/// The ISO/IEEE 11073 (MDC) nomenclature, as used by the IHE PCD profiles: IHE DEV TF-2 App B.8 requires that
/// implementations "use the terms defined in the current version of the Harmonized Rosetta Terminology".
/// </summary>
/// <remarks>
/// The term set is an embedded resource generated from a Rosetta Terminology Mapping Management System (RTMMS)
/// export by <c>app/scripts/import-mdc-terms.mjs</c>; see <c>Resources/mdc-terms.provenance.md</c> for its source
/// and attribution. It is loaded on first use, since most messages never reference a coded field.
/// </remarks>
public static class MdcTerminology
{
    #region Non-Public Data Members

    private const string ResourceName = "SynapticLens.Hl7.Core.Resources.mdc-terms.jsonl";

    private static readonly Lazy<FrozenDictionary<int, MdcTerm>> Terms = new(Load);

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The shape of one line of the embedded term set.
    /// </summary>
    private sealed record TermRecord(
        [property: JsonPropertyName("code")] int Code,
        [property: JsonPropertyName("refIds")] IReadOnlyList<string> RefIds,
        [property: JsonPropertyName("status")] string Status,
        [property: JsonPropertyName("units")] IReadOnlyList<int>? Units,
        [property: JsonPropertyName("enumValues")] IReadOnlyList<int>? EnumValues,
        [property: JsonPropertyName("bodySites")] IReadOnlyList<int>? BodySites,
        [property: JsonPropertyName("ucum")] IReadOnlyList<string>? Ucum);

    /// <summary>
    /// Groups RTMMS's many status values into the few distinctions that change a verdict. RTMMS publishes more
    /// than a dozen (several are ballot-stage wordings of the same state), so mapping them here keeps that
    /// vocabulary out of the validator.
    /// </summary>
    private static MdcTermStatus ClassifyStatus(string status)
    {
        if (status.StartsWith("Published", StringComparison.OrdinalIgnoreCase)
            || status.StartsWith("Accepted", StringComparison.OrdinalIgnoreCase))
        {
            return MdcTermStatus.Published;
        }

        if (status.StartsWith("Deprecated", StringComparison.OrdinalIgnoreCase))
        {
            return MdcTermStatus.Deprecated;
        }

        if (status.StartsWith("Withdrawn", StringComparison.OrdinalIgnoreCase)
            || status.StartsWith("Rejected", StringComparison.OrdinalIgnoreCase))
        {
            return MdcTermStatus.Retired;
        }

        return MdcTermStatus.Provisional;
    }

    private static FrozenDictionary<int, MdcTerm> Load()
    {
        Dictionary<int, MdcTerm> terms = [];
        foreach (TermRecord record in EmbeddedJsonLines.Read<TermRecord>(ResourceName))
        {
            terms[record.Code] = new MdcTerm(
                record.Code,
                record.RefIds,
                ClassifyStatus(record.Status),
                record.Status,
                record.Units?.ToFrozenSet(),
                record.EnumValues?.ToFrozenSet(),
                record.BodySites?.ToFrozenSet(),
                // Ordinal, because a UCUM symbol is case-sensitive by specification: `mol` and `Mol` are
                // different units, and a case-insensitive set would fold two real spellings into one.
                record.Ucum?.ToFrozenSet(StringComparer.Ordinal));
        }

        return terms.ToFrozenDictionary();
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// How many terms the embedded nomenclature defines.
    /// </summary>
    public static int Count
        => Terms.Value.Count;

    /// <summary>
    /// The term with the given context-free code, or null when the nomenclature does not define it. A term that
    /// is deprecated or retired is still returned — it exists, and the caller decides what that is worth.
    /// </summary>
    public static MdcTerm? Find(int code)
        => Terms.Value.TryGetValue(code, out MdcTerm? term) ? term : null;

    /// <summary>
    /// Every term the embedded nomenclature defines.
    /// </summary>
    /// <remarks>
    /// Exposed so invariants can be asserted over the whole generated set rather than over a handful of sampled
    /// codes. The set is converted from an external export by a script, so the properties worth holding are
    /// properties of *all* of it — that no reference id carries an annotation, for one, which a sampled check
    /// would have kept missing.
    /// </remarks>
    public static IEnumerable<MdcTerm> All
        => Terms.Value.Values;

    #endregion
}
