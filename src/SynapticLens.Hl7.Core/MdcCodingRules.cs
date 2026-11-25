using System.Globalization;
using SynapticLens.Hl7.Core.Models;
using static SynapticLens.Hl7.Core.SegmentFields;

namespace SynapticLens.Hl7.Core;

/// <summary>
/// The rules that read a coded field against the ISO/IEEE 11073 nomenclature (<see cref="MdcTerminology"/>):
/// that a code claiming to be MDC names a real, current term, and that an observation's units, value and body
/// site are among those the nomenclature pairs with its metric.
/// </summary>
/// <remarks>
/// Every rule here is silent unless the field says it is MDC-coded, and none decides whether it runs: that is
/// <see cref="Hl7Validator"/>'s to decide, alongside every other rule family.
/// </remarks>
internal static class MdcCodingRules
{
    #region Non-Public Data Members

    // HL7 Table 0396's identifier for the Unified Code for Units of Measure. Named beside the device
    // nomenclature because OBX-6 routinely carries both: the MDC triplet, then UCUM as the alternate.
    private const string UcumNomenclature = "UCUM";

    private const int ObxObservationId = 3;
    private const int ObxObservationValue = 5;
    private const int ObxUnits = 6;

    // "Observation Site", the field the PCD profiles name for where a metric was measured. Read from their
    // imported OBX definitions rather than assumed: DEC's PCD-01, ACM's PCD-04, IDCO's PCD-09 and IPEC's PCD-10
    // all state it at position 20 as a CWE, required-if-known in their constrained OBX flavour.
    private const int ObxObservationSite = 20;

    // The coding-system name a field gives when it claims the device nomenclature.
    internal const string DeviceNomenclature = "MDC";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Checks a coded field against the ISO/IEEE 11073 nomenclature — but only when the field <em>says</em> it is
    /// MDC-coded. That is what keeps the rule honest: IHE PCD lets an observation fall back to LOINC, SNOMED CT or
    /// a locally agreed scheme (App B.8), so nothing here requires MDC. The claim enforced is only that a field
    /// declaring itself MDC names a real, current term.
    /// </summary>
    internal static void ValidateCoding(
        ParsedMessage msg, string[] fields, string segment, int occurrence, int field,
        List<ValidationResult> results)
    {
        if (!string.Equals(ComponentAt(fields, field, 3, msg.Encoding), DeviceNomenclature, StringComparison.Ordinal))
        {
            return;
        }

        string rawCode = ComponentAt(fields, field, 1, msg.Encoding);
        string refId = ComponentAt(fields, field, 2, msg.Encoding);

        // **The parse is its own statement, so the `if` below decides nothing but the branch.** A mutant
        // replaces a whole condition with `true` or `false`; with the call inline there, `code` is never
        // assigned — or its declaration disappears with the expression — and the CS0165 that follows cannot be
        // attributed to one mutant, so Stryker rolls back every mutant in the method and the score never
        // mentions it. Hoisting the call keeps it running under every mutant of the condition. (Initialising
        // the variable instead is what IDE0059 and IDE0018 refuse, and both are errors here.)
        bool isNumeric = int.TryParse(rawCode, NumberStyles.None, CultureInfo.InvariantCulture, out int code);
        if (!isNumeric)
        {
            results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.MdcUnknownCode, segment, occurrence, field,
                $"{segment}.{field} '{rawCode}' is not a numeric {DeviceNomenclature} code."));
            return;
        }

        MdcTerm? term = MdcTerminology.Find(code);
        if (term is null)
        {
            results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.MdcUnknownCode, segment, occurrence, field,
                $"{segment}.{field} code {code} is not defined in the {DeviceNomenclature} nomenclature."));
            return;
        }

        // Both halves identify the term independently, so a pair naming two different terms identifies neither.
        // A code may have several published names, all of them correct, so the test is membership rather than
        // equality — comparing against one arbitrarily chosen name rejected conformant messages for 6,703 codes.
        if (!string.IsNullOrEmpty(refId) && !term.RefIds.Contains(refId, StringComparer.Ordinal))
        {
            results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.MdcCodeNameMismatch, segment, occurrence, field,
                $"{segment}.{field} code {code} is {NameList(term)}, but the reference id says '{refId}'."));
        }

        // Existence is the Error and lifecycle is the Warning: MdcUnknownCode above already refuses a code the
        // nomenclature does not define, so everything a *defined* term can be reduces to advice. That is the
        // reasoning deprecation already had — devices in the field keep emitting these — and the profile
        // publisher's own PCD-10 reference message emits four rejected codes, which is as direct as the evidence
        // gets. Our judgement, not an IHE mandate, and recorded as such in the requirement.
        //
        // The detail quotes the nomenclature's own status word. Paraphrasing it called a *rejected* term
        // withdrawn, and stated the withdrawal of the 86 marked pending a ballot as settled fact.
        //
        // Provisional says nothing at all: it is a term on its way in rather than out.
        switch (term.Status)
        {
            case MdcTermStatus.Retired:
            case MdcTermStatus.Deprecated:
                results.Add(new ValidationResult(msg.Index, Severity.Warning, ValidationRules.MdcTermStatus, segment, occurrence, field,
                    $"{segment}.{field} term {NameList(term)} is marked '{term.RawStatus}' in the nomenclature."));
                break;
            default:
                break;
        }
    }

    /// <summary>
    /// Every nomenclature rule an OBX segment is subject to, in order: the coding of OBX-3 and OBX-6, then OBX-6,
    /// OBX-5 and OBX-20 against what the nomenclature pairs with the metric in OBX-3.
    /// </summary>
    /// <remarks>
    /// The observation identifier and its units are both drawn from the device nomenclature when they say they
    /// are, so both are checked; neither is required to use it.
    /// </remarks>
    internal static void ValidateObservation(
        ParsedMessage msg, string[] fields, int occurrence, List<ValidationResult> results)
    {
        ValidateCoding(msg, fields, Hl7Segments.Obx, occurrence, ObxObservationId, results);
        ValidateCoding(msg, fields, Hl7Segments.Obx, occurrence, ObxUnits, results);
        ValidateUnits(msg, fields, Hl7Segments.Obx, occurrence, results);
        ValidateUcumUnits(msg, fields, Hl7Segments.Obx, occurrence, results);
        ValidateEnumeration(msg, fields, Hl7Segments.Obx, occurrence, results);
        ValidateBodySite(msg, fields, Hl7Segments.Obx, occurrence, results);
    }

    /// <summary>
    /// A term's published names, quoted, for a diagnostic that has to say which term it means.
    /// </summary>
    private static string NameList(MdcTerm term)
        => string.Join(" or ", term.RefIds.Select(r => $"'{r}'"));

    /// <summary>
    /// The codes a metric admits, in order, each named where the nomenclature defines it — the list a finding
    /// quotes so the reader can see what would have been accepted.
    /// </summary>
    private static string Listing(IReadOnlySet<int> codes)
        => string.Join(", ", codes.Order().Select(c =>
            MdcTerminology.Find(c) is MdcTerm term ? $"{c} ({NameList(term)})" : c.ToString(CultureInfo.InvariantCulture)));

    /// <summary>
    /// The metric OBX-3 names, when it names one in the device nomenclature by a code the nomenclature defines;
    /// otherwise null, and the pairing rules have nothing to judge against.
    /// </summary>
    private static MdcTerm? MetricOf(ParsedMessage msg, string[] fields, out int metricCode)
    {
        if (!string.Equals(ComponentAt(fields, ObxObservationId, 3, msg.Encoding), DeviceNomenclature, StringComparison.Ordinal)
            || !int.TryParse(ComponentAt(fields, ObxObservationId, 1, msg.Encoding), NumberStyles.None,
                CultureInfo.InvariantCulture, out metricCode))
        {
            metricCode = 0;
            return null;
        }

        return MdcTerminology.Find(metricCode);
    }

    /// <summary>
    /// The MDC-coded codes in a repeating field that <paramref name="listed"/> does not admit, one per offending
    /// repetition. Each repetition is judged on its own, so a code the metric does not admit cannot hide behind
    /// one it does; a repetition coded in another system is not this rule's to judge.
    /// </summary>
    private static IEnumerable<int> UnlistedCodes(string value, EncodingChars encoding, IReadOnlySet<int> listed)
    {
        foreach (string repetition in value.Split(encoding.Repetition))
        {
            string[] components = repetition.Split(encoding.Component);
            string system = components.Length > 2 ? components[2] : string.Empty;
            if (string.Equals(system, DeviceNomenclature, StringComparison.Ordinal)
                && int.TryParse(components[0], NumberStyles.None, CultureInfo.InvariantCulture, out int code)
                && !listed.Contains(code))
            {
                yield return code;
            }
        }
    }

    /// <summary>
    /// Checks that an observation's units are among those the nomenclature lists for its metric.
    /// <para>
    /// A <see cref="Severity.Warning"/>, and cited to our own design rather than to IHE: the framework requires
    /// Rosetta <em>terms</em> (App B.8), but nowhere states that OBX-6 must be one of the units RTMMS pairs with
    /// OBX-3. Reporting a mismatch as an Error would present a reference pairing as a normative constraint.
    /// </para>
    /// <para>
    /// Silent unless both fields are MDC-coded and the metric has a unit list — which is roughly 2,887 of the
    /// nomenclature's 48,287 terms, since most state no units and 675 state them unresolvably.
    /// </para>
    /// </summary>
    private static void ValidateUnits(
        ParsedMessage msg, string[] fields, string segment, int occurrence, List<ValidationResult> results)
    {
        if (!string.Equals(ComponentAt(fields, ObxObservationId, 3, msg.Encoding), DeviceNomenclature, StringComparison.Ordinal)
            || !string.Equals(ComponentAt(fields, ObxUnits, 3, msg.Encoding), DeviceNomenclature, StringComparison.Ordinal))
        {
            return;
        }

        // Both parses are their own statements, for the reason given in ValidateCoding — a condition a mutant
        // rewrites must not be the only thing that assigns what the method reads afterwards. They no longer
        // short-circuit, which costs one `int.TryParse` on a message that names no metric.
        bool haveMetric = int.TryParse(ComponentAt(fields, ObxObservationId, 1, msg.Encoding), NumberStyles.None,
            CultureInfo.InvariantCulture, out int metricCode);
        bool haveUnit = int.TryParse(ComponentAt(fields, ObxUnits, 1, msg.Encoding), NumberStyles.None,
            CultureInfo.InvariantCulture, out int unitCode);
        if (!haveMetric || !haveUnit)
        {
            return; // Not a resolvable pair — the code rules above have already spoken.
        }

        MdcTerm? metric = MdcTerminology.Find(metricCode);
        if (metric?.Units is null || metric.Units.Contains(unitCode))
        {
            return;
        }

        results.Add(new ValidationResult(msg.Index, Severity.Warning, ValidationRules.MdcUnitNotListedForMetric,
            segment, occurrence, ObxUnits,
            $"{segment}.{ObxUnits} unit {unitCode} is not among those the nomenclature lists for metric "
            + $"{metricCode} {NameList(metric)}: {Listing(metric.Units)}."));
    }

    /// <summary>
    /// OBX-6's UCUM alternate coding against the MDC unit it accompanies.
    /// </summary>
    /// <remarks>
    /// A CWE may state the same concept twice — the triplet in components 1-3 and an alternate in 4-6 — and the
    /// IHE PCD reference messages state units exactly that way:
    /// <c>263762^MDC_DIM_MILLI_L^MDC^mL^mL^UCUM</c>. The two halves are then a claim the message makes about
    /// itself, and nothing else in this validator checks that a message agrees with itself about its own units:
    /// millilitres in MDC beside litres in UCUM is a contradiction no other rule reads.
    /// <para>
    /// Deliberately silent unless the message has said enough to be wrong. No alternate coding is the common
    /// case and not a defect; an alternate in some other system is permitted, since nothing requires UCUM; and a
    /// unit the nomenclature publishes no UCUM spelling for cannot be judged at all — 443 units have one, which
    /// leaves most terms unjudged and must leave them unreported rather than unlisted.
    /// </para>
    /// <para>
    /// A Warning, on the reasoning its neighbours use: the framework requires nomenclature terms, and does not
    /// require the two codings to be given together — but where both are given, only one of them can be right.
    /// </para>
    /// </remarks>
    private static void ValidateUcumUnits(
        ParsedMessage msg, string[] fields, string segment, int occurrence, List<ValidationResult> results)
    {
        if (!string.Equals(ComponentAt(fields, ObxUnits, 3, msg.Encoding), DeviceNomenclature, StringComparison.Ordinal)
            || !string.Equals(ComponentAt(fields, ObxUnits, 6, msg.Encoding), UcumNomenclature, StringComparison.Ordinal))
        {
            return;
        }

        string stated = ComponentAt(fields, ObxUnits, 4, msg.Encoding);

        // Its own statement, for the reason given in ValidateCoding.
        bool haveUnit = int.TryParse(ComponentAt(fields, ObxUnits, 1, msg.Encoding), NumberStyles.None,
            CultureInfo.InvariantCulture, out int unitCode);
        if (stated.Length == 0 || !haveUnit)
        {
            return; // Nothing to compare, or an unresolvable code the MDC code rules have already spoken about.
        }

        MdcTerm? unit = MdcTerminology.Find(unitCode);
        if (unit?.Ucum is null || unit.Ucum.Contains(stated))
        {
            return;
        }

        string listed = string.Join(", ", unit.Ucum.Order(StringComparer.Ordinal));
        results.Add(new ValidationResult(msg.Index, Severity.Warning, ValidationRules.MdcUcumUnitMismatch,
            segment, occurrence, ObxUnits,
            $"{segment}.{ObxUnits} states unit {unitCode} {NameList(unit)} as '{stated}' in UCUM, which is not "
            + $"how the nomenclature spells it: {listed}."));
    }

    /// <summary>
    /// OBX-5 against the values the nomenclature enumerates for the metric in OBX-3.
    /// <para>
    /// The sibling of <see cref="ValidateUnits"/>, one field over, and a <em>Warning</em> for the same reason:
    /// App B.8 requires Rosetta <em>terms</em>, but nowhere states that OBX-5 must be one of the values RTMMS
    /// pairs with OBX-3, so an Error would present a reference pairing as a normative constraint.
    /// </para>
    /// <para>
    /// Unlike the units field, <b>OBX-5 repeats</b>, and a multi-valued enumerated observation is legitimate — so
    /// each repetition is judged on its own, or a wrong value could hide behind a right one.
    /// </para>
    /// <para>
    /// Silent unless both fields are MDC-coded and the metric is enumerated, which is 351 of the nomenclature's
    /// 48,287 terms; most state no enumeration at all.
    /// </para>
    /// </summary>
    private static void ValidateEnumeration(
        ParsedMessage msg, string[] fields, string segment, int occurrence, List<ValidationResult> results)
    {
        MdcTerm? metric = MetricOf(msg, fields, out int metricCode);
        if (metric?.EnumValues is null)
        {
            return;
        }

        foreach (int valueCode in UnlistedCodes(FieldAt(fields, ObxObservationValue), msg.Encoding, metric.EnumValues))
        {
            results.Add(new ValidationResult(msg.Index, Severity.Warning, ValidationRules.MdcValueNotListedForMetric,
                segment, occurrence, ObxObservationValue,
                $"{segment}.{ObxObservationValue} value {valueCode} is not among those the nomenclature enumerates "
                + $"for metric {metricCode} {NameList(metric)}: {Listing(metric.EnumValues)}."));
        }
    }

    /// <summary>
    /// OBX-20 against the body sites the nomenclature lists for the metric in OBX-3.
    /// <para>
    /// The third of the family, and a <em>Warning</em> for the reason the other two are: App B.8 requires Rosetta
    /// terms, but nowhere states that the site in OBX-20 must be one of those RTMMS pairs with OBX-3, so an Error
    /// would present a reference pairing as a normative constraint.
    /// </para>
    /// <para>
    /// The field is OBX-20 because the imported profiles say so — every PCD transaction's OBX definition names
    /// position 20 "Observation Site" as a CWE — rather than because a field number was inferred from a name.
    /// </para>
    /// <para>
    /// Judged per repetition, as OBX-5 is: a site the metric does not admit must not hide behind one it does.
    /// Silent unless both fields are MDC-coded and the metric lists sites, which is 158 of the nomenclature's
    /// 48,287 terms.
    /// </para>
    /// </summary>
    private static void ValidateBodySite(
        ParsedMessage msg, string[] fields, string segment, int occurrence, List<ValidationResult> results)
    {
        MdcTerm? metric = MetricOf(msg, fields, out int metricCode);
        if (metric?.BodySites is null)
        {
            return;
        }

        foreach (int siteCode in UnlistedCodes(FieldAt(fields, ObxObservationSite), msg.Encoding, metric.BodySites))
        {
            results.Add(new ValidationResult(msg.Index, Severity.Warning, ValidationRules.MdcBodySiteNotListedForMetric,
                segment, occurrence, ObxObservationSite,
                $"{segment}.{ObxObservationSite} body site {siteCode} is not among those the nomenclature lists "
                + $"for metric {metricCode} {NameList(metric)}: {Listing(metric.BodySites)}."));
        }
    }

    #endregion

    #region Public Interface

    #endregion
}
