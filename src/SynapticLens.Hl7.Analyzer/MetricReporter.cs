using System.Globalization;
using SynapticLens.Hl7.Analyzer.Models;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;
using static SynapticLens.Hl7.Core.SegmentFields;

namespace SynapticLens.Hl7.Analyzer;

/// <summary>
/// Summarises the numeric observations a device sent, per metric, on as few scales as the units allow.
/// </summary>
/// <remarks>
/// The first thing in this application to read an observation's <em>value</em>. Everything else measures the
/// shape of a trace — when messages arrived, whether they conform — so a set carrying a thousand tidal volumes
/// could say how many messages there were and nothing about what they said.
/// <para>
/// **Aggregates are converted, not just individual values, and that is only sound because the units that would
/// break it are refused.** A UCUM conversion between two ordinary units is a multiplication by a fixed factor,
/// so a minimum, a maximum and a sum all scale with it. The units where that fails are the ones defined by a
/// *function* — Celsius has an offset, decibels a logarithm — and <see cref="UcumUnits"/> declines those, which
/// is what keeps this from quietly averaging a Fahrenheit and a Celsius into a temperature nobody recorded.
/// </para>
/// </remarks>
public class MetricReporter
{
    #region Non-Public Data Members

    private const string DeviceNomenclature = "MDC";
    private const int ObxObservationId = 3;
    private const int ObxValue = 5;
    private const int ObxUnits = 6;

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// One numeric, nomenclature-coded observation: which metric, in which unit, and how much.
    /// </summary>
    private readonly record struct Reading(int MetricCode, int UnitCode, decimal Value);

    /// <summary>
    /// Every reading in the set that this can summarise, skipping the ones it cannot.
    /// </summary>
    /// <remarks>
    /// Three things must all hold, and each exclusion is deliberate rather than defensive. The metric and the
    /// unit must both be **nomenclature-coded**, because a metric identified in some other system cannot be
    /// grouped with one identified in this one — the codes are not comparable and pretending otherwise would
    /// merge two different measurements. And the value must **parse as a number**: OBX-5 carries coded values,
    /// text and structured types too, and a mean of those is not a thing.
    /// </remarks>
    private static IEnumerable<Reading> ReadingsOf(ParsedMessage message)
    {
        if (!message.Segments.TryGetValue(Hl7Segments.Obx, out List<string[]>? occurrences))
        {
            yield break;
        }

        foreach (string[] fields in occurrences)
        {
            if (!string.Equals(ComponentAt(fields, ObxObservationId, 3, message.Encoding), DeviceNomenclature, StringComparison.Ordinal)
                || !string.Equals(ComponentAt(fields, ObxUnits, 3, message.Encoding), DeviceNomenclature, StringComparison.Ordinal))
            {
                continue;
            }

            if (!int.TryParse(ComponentAt(fields, ObxObservationId, 1, message.Encoding), NumberStyles.None,
                    CultureInfo.InvariantCulture, out int metricCode)
                || !int.TryParse(ComponentAt(fields, ObxUnits, 1, message.Encoding), NumberStyles.None,
                    CultureInfo.InvariantCulture, out int unitCode)
                || ObxValue >= fields.Length
                || !decimal.TryParse(fields[ObxValue], NumberStyles.Float, CultureInfo.InvariantCulture, out decimal value))
            {
                continue;
            }

            yield return new Reading(metricCode, unitCode, value);
        }
    }

    /// <summary>
    /// How this unit should be written in a report, and whether anything can be converted to it.
    /// </summary>
    /// <remarks>
    /// A unit the nomenclature spells no usable UCUM way still gets a name — its reference id, or failing that
    /// its code — because a group has to be labelled whether or not it can be converted. What it does not get is
    /// a UCUM expression, and that absence is what stops it being merged with anything.
    /// </remarks>
    private static (string Label, string? Ucum) DescribeUnit(int unitCode)
    {
        MdcTerm? unit = MdcTerminology.Find(unitCode);
        string? ucum = UcumUnits.UsableSpelling(unit?.Ucum);
        string label = ucum
            ?? (unit is { RefIds.Count: > 0 } named ? named.RefIds[0] : null)
            ?? unitCode.ToString(CultureInfo.InvariantCulture);
        return (label, ucum);
    }

    /// <summary>
    /// Brings one unit's readings onto <paramref name="targetUcum"/>, or reports that they will not come.
    /// </summary>
    /// <remarks>
    /// **The two ways a bucket can refuse are one branch on purpose.** A unit the nomenclature spells no usable
    /// UCUM way and a unit whose spelling the engine declines to convert are different causes with the same
    /// consequence — this bucket keeps its own scale — and splitting them left the second reachable only by a
    /// pair of units that canonicalise alike and still will not convert. That is a real case and an awkward one
    /// to construct, so a test covered the first branch, a plant on the second passed, and the branch was
    /// guarded by nothing. One branch is one thing to test.
    /// <para>
    /// **All or nothing**: a partly converted bucket would put some readings on one scale and some on another
    /// under a single label, which is worse than two honest groups.
    /// </para>
    /// </remarks>
    private static bool TryBring(IEnumerable<Reading> readings, string? targetUcum, out List<decimal> converted)
    {
        converted = [];
        if (targetUcum is null)
        {
            return false;
        }

        foreach (Reading reading in readings)
        {
            (_, string? sourceUcum) = DescribeUnit(reading.UnitCode);
            if (sourceUcum is null || !UcumUnits.TryConvert(reading.Value, sourceUcum, targetUcum, out decimal value))
            {
                converted = [];
                return false;
            }

            converted.Add(value);
        }

        return converted.Count > 0;
    }

    /// <summary>
    /// Folds one metric's per-unit buckets onto as few scales as the units permit.
    /// </summary>
    /// <remarks>
    /// The largest bucket is the target, so the commonest unit in the trace is the one the report is stated in
    /// and the common case converts nothing at all. A bucket that will not convert to it keeps its own scale
    /// rather than being dropped or forced: two temperature groups say more than one wrong one.
    /// </remarks>
    private static IEnumerable<MetricSummary> Fold(int metricCode, IReadOnlyList<IGrouping<int, Reading>> byUnit)
    {
        MdcTerm? metric = MdcTerminology.Find(metricCode);
        string metricName = metric is { RefIds.Count: > 0 } named
            ? named.RefIds[0]
            : metricCode.ToString(CultureInfo.InvariantCulture);

        List<IGrouping<int, Reading>> remaining = [.. byUnit.OrderByDescending(g => g.Count()).ThenBy(g => g.Key)];
        while (remaining.Count > 0)
        {
            IGrouping<int, Reading> target = remaining[0];
            remaining.RemoveAt(0);
            (string label, string? targetUcum) = DescribeUnit(target.Key);

            List<decimal> values = [.. target.Select(r => r.Value)];
            for (int i = remaining.Count - 1; i >= 0; i--)
            {
                if (!TryBring(remaining[i], targetUcum, out List<decimal> converted))
                {
                    continue;
                }

                values.AddRange(converted);
                remaining.RemoveAt(i);
            }

            yield return new MetricSummary(
                MetricCode: metricCode,
                MetricName: metricName,
                Unit: label,
                Count: values.Count,
                Min: values.Min(),
                Max: values.Max(),
                Mean: values.Sum() / values.Count);
        }
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// Summarises one device's numeric observations, one entry per metric and scale.
    /// </summary>
    /// <param name="messages">The device's messages, in any order.</param>
    /// <returns>
    /// One summary per metric where every unit converts, and one per irreconcilable scale where they do not.
    /// Empty when the set carries no numeric nomenclature-coded observation, which is the ordinary answer for a
    /// set of acknowledgements or queries.
    /// </returns>
    public IReadOnlyList<MetricSummary> Report(IReadOnlyList<ParsedMessage> messages)
        => [.. messages
            .SelectMany(ReadingsOf)
            .GroupBy(r => r.MetricCode)
            .OrderBy(g => g.Key)
            .SelectMany(metric => Fold(metric.Key, [.. metric.GroupBy(r => r.UnitCode)]))];

    #endregion
}
