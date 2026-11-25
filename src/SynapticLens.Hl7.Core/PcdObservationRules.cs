using System.Globalization;
using SynapticLens.Hl7.Core.Models;
using static SynapticLens.Hl7.Core.SegmentFields;

namespace SynapticLens.Hl7.Core;

/// <summary>
/// The observation rules IHE PCD states over a message in document order: the OBX containment tree of App B.8.3,
/// the Report Alert result status of App B.8.6, and the waveform rules of the WCM content module.
/// </summary>
/// <remarks>
/// <see cref="Hl7Validator"/> decides everything about <em>whether</em> these apply — that PCD is in force, that
/// WCM is, that the message is a Report Alert, and where a published profile already requires a field the content
/// module would otherwise tighten — and passes those answers in. This class only walks, gathers and reports.
/// <para>
/// The walk also carries the device nomenclature checks, calling <see cref="MdcCodingRules"/> as it crosses each
/// OBR and OBX. That is a sibling call rather than a precedence decision: PCD is what makes MDC the nomenclature,
/// and one walk in document order keeps the findings in the order the segments appear.
/// </para>
/// </remarks>
internal static class PcdObservationRules
{
    #region Non-Public Data Members

    // App B.8.3 — the containment path is <MDS>.<VMD>.<Channel>.<Metric>, optionally followed by a facet and
    // subfacet, "where each number is a nonnegative integer".
    private const int ContainmentMinDepth = 4;
    private const int ContainmentMaxDepth = 6;

    // App B.8.6 — a Report Alert is final by definition, superseded by further reports rather than revised.
    private const string FinalResultStatus = "F";

    private const int ObxValueType = 2;
    private const int ObxObservationId = 3;
    private const int ObxObservationDateTime = 14;

    private const int ObrObservationStart = 7;
    private const int ObrObservationEnd = 8;

    // WCM Rev 1.3 §X.Y.4.1 — waveform samples are carried as a Numeric Array, which is what tells a waveform
    // observation apart from an attribute describing one.
    private const string NumericArrayValueType = "NA";

    // WCM Rev 1.3 §X.Y.4.2, Table X.Y.4.2-1 — the two attributes the table's "P/R" column stands for: either the
    // period between samples or the rate of them, one or the other, never both required.
    private static readonly HashSet<string> WaveformSamplingAttributes =
        new(StringComparer.Ordinal) { "MDC_ATTR_TIME_PD_SAMP", "MDC_ATTR_SAMPLE_RATE" };

    // WCM Rev 1.3 — the universal service ids (OBR-4) that mark an order's observations as a waveform group:
    // continuous waveforms, and non-continuous ones such as snapshots and snippets.
    private static readonly string[] WaveformServiceCodes = ["69121", "69122"];

    // WCM Rev 1.3 §X.Y.4 — the value type each waveform attribute is carried as, one entry per attribute whose
    // own segment table states one. Keyed by the MDC reference id rather than by the numeric code, because the
    // supplement writes the same attribute both ways: "67945^MDC_ATTR_SA_MSMT_RES^MDC" in one example and
    // "^MDC_ATTR_SAMPLE_RATE^MDC" in another, so a code-keyed rule would miss half of them.
    //
    // MDC_ATTR_SA_MSMT_RES is the one row not read off a table: §X.Y.4.5 states outright that the scale factor
    // shall be conveyed by that attribute "as a value of type 'NM' in OBX-5", which is the stronger statement.
    // MDC_ATTR_NU_MSMT_RES is deliberately absent — it appears in the containment hierarchy and nowhere else, so
    // nothing states its value type, and being SA_MSMT_RES's sibling is not evidence.
    private static readonly Dictionary<string, string> WaveformAttributeValueTypes = new(StringComparer.Ordinal)
    {
        ["MDC_ATTR_TIME_PD_SAMP"] = "NM",       // §X.Y.4.2 — sample period
        ["MDC_ATTR_SAMPLE_RATE"] = "NM",        // §X.Y.4.2 — sample rate
        ["MDC_ATTR_SAMPLE_COUNT"] = "NM",       // §X.Y.4.3 — cumulative sample count
        ["MDC_ATTR_SA_MSMT_RES"] = "NM",        // §X.Y.4.5 — sample measurement resolution
        ["MDC_ATTR_WAV_ENCODING"] = "NM",       // §X.Y.4.6 — encoding scheme
        ["MDC_ATTR_SPD_SWEEP_DEFAULT"] = "NM",  // display — default sweep speed
        ["MDC_ATTR_DATA_RANGE"] = "NR",         // §X.Y.4.7 — valid data range
        ["MDC_ATTR_SCALE_RANGE"] = "NR",        // display — bottom and top of scale
        ["MDC_ATTR_SCALE_RANGE_SIZE"] = "NR",   // display — physical size of that scale
        ["MDC_ATTR_PHYS_RANGE"] = "NR",         // display — physiological range
        ["MDC_ATTR_GRID_VIS"] = "NA",           // display — grid rows
        ["MDC_ATTR_VIS_COLOR"] = "NA",          // display — R^G^B
        ["MDC_ATTR_FILTER_LABEL_STRING"] = "ST", // display — structured filter label
    };

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The OBX containment rules of IHE DEV TF-2 App B.8.3, run over the message in document order so that
    /// sub-id uniqueness can be scoped to each OBR group as the framework specifies.
    /// </summary>
    /// <remarks>
    /// Three answers arrive from the validator rather than being worked out here: <paramref name="waveformsApply"/>
    /// (the WCM module is in force), <paramref name="isReportAlert"/> (App B.8.6's result status rule reaches
    /// this message), and <paramref name="profileAlreadyRequires"/> — given a segment's position in the message,
    /// its fields and a field number, whether the published profile already requires that field there, in which
    /// case the module's tightening of it would report one defect twice.
    /// </remarks>
    internal static void Validate(
        ParsedMessage msg, int[] occurrences, bool waveformsApply, bool isReportAlert,
        Func<int, string[], int, bool> profileAlreadyRequires, List<ValidationResult> results)
    {
        HashSet<string> subIdsInOrder = new(StringComparer.Ordinal);
        bool inWaveformGroup = false;
        WaveformTimingScope timing = new();

        // Indexed rather than a foreach: the position in document order is what ties a segment back to the
        // placement the profile check resolved for it, and so to what that check already reported. Distinct from
        // occurrences[position], which is *which OBX this is* and goes on the finding.
        for (int position = 0; position < msg.OrderedSegments.Count; position++)
        {
            (string id, string[] fields) = msg.OrderedSegments[position];
            int occurrence = occurrences[position];

            if (string.Equals(id, Hl7Segments.Obr, StringComparison.Ordinal))
            {
                // The order that is ending is judged before the one that is starting replaces it. Waveform timing
                // cannot be decided as the walk passes each row: the supplement lets one sampling attribute stand
                // for every waveform segment under an order, so it may appear *after* the observation it times.
                ReportUnresolvedWaveformTiming(msg, timing, results);
                timing = new WaveformTimingScope
                {
                    HasStartTime = !string.IsNullOrEmpty(FieldAt(fields, ObrObservationStart)),
                    HasEndTime = !string.IsNullOrEmpty(FieldAt(fields, ObrObservationEnd)),
                };

                subIdsInOrder.Clear(); // a new order begins a new containment scope
                MdcCodingRules.ValidateCoding(msg, fields, Hl7Segments.Obr, occurrence, 4, results);

                // WCM Rev 1.3 — the universal service id in OBR-4 is what marks this order's observations as a
                // waveform group. Only meaningful when the module is enabled: without it these are ordinary
                // observations that happen to carry a waveform service id.
                inWaveformGroup = waveformsApply
                    && WaveformServiceCodes.Contains(ComponentAt(fields, 4, 1, msg.Encoding), StringComparer.Ordinal);
                continue;
            }

            if (!string.Equals(id, Hl7Segments.Obx, StringComparison.Ordinal))
            {
                continue;
            }

            MdcCodingRules.ValidateObservation(msg, fields, occurrence, results);

            string subId = fields.Length > 4 ? fields[4] : string.Empty;
            int[]? containment = string.IsNullOrEmpty(subId) ? null : ContainmentPath(subId);

            // App B.8.6 constrains the *alert observations* of a report alert. It does not reach the rows that
            // merely place the device in the containment tree: those carry no result, and the profile publisher's
            // own reference alert values them 'X' while every row carrying an alert value uses 'F'. Scoping this
            // to non-device rows is what stops the rule rejecting that message.
            if (isReportAlert && !(containment is not null && IsDeviceRelated(containment)))
            {
                string resultStatus = fields.Length > 11 ? fields[11] : string.Empty;
                if (!string.IsNullOrEmpty(resultStatus)
                    && !string.Equals(resultStatus, FinalResultStatus, StringComparison.Ordinal))
                {
                    results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.ObxAlertResultStatus, Hl7Segments.Obx, occurrence, 11,
                        $"OBX.11 is '{resultStatus}', but a report alert observation is final by definition and requires '{FinalResultStatus}'."));
                }
            }

            // Inside a waveform group the content module tightens two fields the base profile leaves optional —
            // unless the published profile already requires them here, in which case it is the narrower claim and
            // reporting both would be one defect twice. The validator answers that per occurrence rather than per
            // message; see its ProfileAlreadyRequires for why.
            if (inWaveformGroup)
            {
                if (string.IsNullOrEmpty(subId) && !profileAlreadyRequires(position, fields, 4))
                {
                    results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.WcmSubIdRequired, Hl7Segments.Obx, occurrence, 4,
                        "OBX.4 is required for observations in a waveform group."));
                }

                if ((fields.Length <= 3 || string.IsNullOrEmpty(fields[3])) && !profileAlreadyRequires(position, fields, 3))
                {
                    results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.WcmObservationIdRequired, Hl7Segments.Obx, occurrence, 3,
                        "OBX.3 is required for observations in a waveform group."));
                }

                ValidateWaveformAttributeValueType(msg, fields, occurrence, results);
                GatherWaveformTiming(msg, fields, occurrence, timing);
            }

            // OBX-4 is conditional (Table B.8-1), so outside a waveform group an absent sub-id is not a defect.
            if (string.IsNullOrEmpty(subId))
            {
                continue;
            }

            int[]? path = containment;
            if (path is null)
            {
                results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.ObxSubIdFormat, Hl7Segments.Obx, occurrence, 4,
                    $"OBX.4 '{subId}' is not a containment path of {ContainmentMinDepth} to {ContainmentMaxDepth} nonnegative integers."));
                continue;
            }

            if (!subIdsInOrder.Add(subId))
            {
                results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.ObxSubIdDuplicate, Hl7Segments.Obx, occurrence, 4,
                    $"OBX.4 '{subId}' repeats within one order, so the observation cannot be placed in the containment tree."));
            }

            // Device-related observations name their device from the device nomenclature. Measurements are left
            // alone: the framework lets them fall back to LOINC, SNOMED CT or a locally agreed scheme.
            if (!IsDeviceRelated(path))
            {
                continue;
            }

            string codingSystem = ComponentAt(fields, 3, 3, msg.Encoding);
            if (!string.IsNullOrEmpty(codingSystem)
                && !string.Equals(codingSystem, MdcCodingRules.DeviceNomenclature, StringComparison.Ordinal))
            {
                results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.ObxDeviceCode, Hl7Segments.Obx, occurrence, 3,
                    $"OBX.3 identifies a device but is coded '{codingSystem}' rather than '{MdcCodingRules.DeviceNomenclature}'."));
            }
        }

        // The last order has no following OBR to close it, so the end of the message is its boundary. Omitting
        // this loses that order's timing findings entirely — and since most messages carry one order, it would
        // lose nearly all of them while every test built around two orders still passed.
        ReportUnresolvedWaveformTiming(msg, timing, results);
    }

    /// <summary>
    /// Notes what one observation contributes to its order's timing: a sampling attribute, or a waveform whose
    /// samples will need timing.
    /// </summary>
    /// <remarks>
    /// A waveform is recognised by <em>content</em> — value type <c>NA</c> under an identifier that is not one of
    /// the module's own attributes — never by its depth in the containment hierarchy. Both are workable, and the
    /// examples agree on depth where they disagree on the slot numbering, but a content test needs no appeal to a
    /// table this build has already declined to trust. <c>MDC_ATTR_GRID_VIS</c> and <c>MDC_ATTR_VIS_COLOR</c> are
    /// <c>NA</c> too, and the second clause is what excludes them.
    /// </remarks>
    private static void GatherWaveformTiming(
        ParsedMessage msg, string[] fields, int occurrence, WaveformTimingScope timing)
    {
        string refId = ComponentAt(fields, ObxObservationId, 2, msg.Encoding);

        if (WaveformSamplingAttributes.Contains(refId))
        {
            timing.HasSamplingAttribute = true;
            return;
        }

        bool isWaveform = string.Equals(FieldAt(fields, ObxValueType), NumericArrayValueType, StringComparison.Ordinal)
            && !WaveformAttributeValueTypes.ContainsKey(refId);

        if (isWaveform)
        {
            timing.Waveforms.Add((occurrence, !string.IsNullOrEmpty(FieldAt(fields, ObxObservationDateTime))));
        }
    }

    /// <summary>
    /// Reports each waveform under a completed order that none of the supplement's three timing options can place
    /// in time.
    /// </summary>
    /// <remarks>
    /// The options are gathered rather than checked in document order because a sampling attribute may follow the
    /// observation it times. See <see cref="ValidationRules.WcmWaveformTimingUnresolved"/> for why this is a
    /// Warning: the supplement's obligations fall on the reporting and consuming actors, never on the message.
    /// </remarks>
    private static void ReportUnresolvedWaveformTiming(
        ParsedMessage msg, WaveformTimingScope timing, List<ValidationResult> results)
    {
        // Option 3 needs nothing of the observations, so it settles the whole order at once.
        if (timing.HasStartTime && timing.HasEndTime)
        {
            return;
        }

        foreach ((int occurrence, bool hasOwnStartTime) in timing.Waveforms)
        {
            // Option 1 takes the start time from the observation, option 2 from the order; both need the period.
            if (timing.HasSamplingAttribute && (hasOwnStartTime || timing.HasStartTime))
            {
                continue;
            }

            results.Add(new ValidationResult(msg.Index, Severity.Warning,
                ValidationRules.WcmWaveformTimingUnresolved, Hl7Segments.Obx, occurrence, null,
                "No start time and sampling period or rate, and no start and end time on the order, so a "
                    + "consumer cannot place this waveform's samples in time."));
        }
    }

    /// <summary>
    /// Reports a waveform attribute observation whose OBX-2 is not the value type the supplement states for that
    /// attribute. An observation naming no attribute this build knows is left alone.
    /// </summary>
    /// <remarks>
    /// Read from the reference id in OBX-3 rather than the numeric code, for the reason recorded on
    /// <see cref="WaveformAttributeValueTypes"/>. An unvalued OBX-2 is not reported here: whether the field must
    /// be present is the usage rules' claim, and a profile covering the message already makes it.
    /// </remarks>
    private static void ValidateWaveformAttributeValueType(
        ParsedMessage msg, string[] fields, int occurrence, List<ValidationResult> results)
    {
        string refId = ComponentAt(fields, ObxObservationId, 2, msg.Encoding);
        if (!WaveformAttributeValueTypes.TryGetValue(refId, out string? expected))
        {
            return;
        }

        string valueType = fields.Length > ObxValueType ? fields[ObxValueType] : string.Empty;
        if (string.IsNullOrEmpty(valueType) || string.Equals(valueType, expected, StringComparison.Ordinal))
        {
            return;
        }

        results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.WcmAttributeValueType,
            Hl7Segments.Obx, occurrence, ObxValueType,
            $"OBX.{ObxValueType} is '{valueType}', but the waveform attribute {refId} is carried as "
                + $"'{expected}'."));
    }

    /// <summary>
    /// The containment path in OBX-4 split into its levels, or null when it is not a well-formed path. Per
    /// App B.8.3 that is four to six dot-separated nonnegative integers.
    /// </summary>
    private static int[]? ContainmentPath(string subId)
    {
        string[] parts = subId.Split('.');
        if (parts.Length is < ContainmentMinDepth or > ContainmentMaxDepth)
        {
            return null;
        }

        int[] levels = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            // uint rather than int, so a negative level is rejected rather than parsed.
            if (!uint.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out uint level))
            {
                return null;
            }

            levels[i] = (int)level;
        }

        return levels;
    }

    /// <summary>
    /// Whether a containment path describes the device rather than a measurement. App B.8.3: levels below the one
    /// being described are set to zero, and "receiving systems shall recognize from such <em>trailing zeros</em>
    /// in OBX-4 that the segment is device-related" — so the test is the <em>last</em> position, not the metric
    /// position. A path like <c>1.1.0.0.1</c> has a zero metric but names a facet, so it describes an observation
    /// attached to the device rather than the device itself; the profile publisher's own reference alert carries
    /// exactly that shape alongside true device rows (<c>1.0.0.0</c>, <c>1.1.0.0</c>), and treats them differently.
    /// </summary>
    private static bool IsDeviceRelated(int[] path)
        => path[^1] == 0;

    /// <summary>
    /// What one order says about timing its waveforms, gathered as the walk crosses it and judged at its end.
    /// </summary>
    /// <remarks>
    /// A class rather than a struct because it is replaced wholesale at each order boundary and mutated in
    /// between; the observations it collects are the ones a finding would name.
    /// </remarks>
    private sealed class WaveformTimingScope
    {
        #region Non-Public Data Members

        #endregion

        #region Non-Public Properties/Methods

        #endregion

        #region Public Interface

        /// <summary>
        /// Whether the order states an observation start time in OBR-7.
        /// </summary>
        public bool HasStartTime { get; init; }

        /// <summary>
        /// Whether the order states an observation end time in OBR-8.
        /// </summary>
        public bool HasEndTime { get; init; }

        /// <summary>
        /// Whether a sampling period or rate appears anywhere under the order.
        /// </summary>
        public bool HasSamplingAttribute { get; set; }

        /// <summary>
        /// The waveform data observations under the order, as (occurrence, states its own start time) pairs.
        /// </summary>
        public List<(int Occurrence, bool HasOwnStartTime)> Waveforms { get; } = [];

        #endregion
    }

    #endregion

    #region Public Interface

    #endregion
}
