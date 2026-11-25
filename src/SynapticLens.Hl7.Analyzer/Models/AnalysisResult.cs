using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Analyzer.Models;

/// <summary>
/// Tuning for an analysis run.
/// </summary>
public sealed record AnalysisOptions
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// An interval beyond mean + k·stddev is flagged as an outlier.
    /// </summary>
    public double OutlierStdDevK { get; init; } = 3.0;

    /// <summary>
    /// Optional absolute threshold (ms); intervals above this are flagged regardless of stddev.
    /// </summary>
    public long? AbsoluteOutlierMs { get; init; }

    /// <summary>
    /// Also include PV1-3 (location) in the device key.
    /// </summary>
    public bool IncludeLocationInDeviceKey { get; init; }

    /// <summary>
    /// The conformance target compliance is measured against; the default target when unset.
    /// </summary>
    /// <remarks>
    /// Here, on the per-run options, rather than injected into the reporter, where analysis would silently answer
    /// for the wrong profile. The analyser and its reporter are registered as
    /// singletons, so a validator chosen at construction is one answer for every caller, while the question is
    /// per request: the same capture is asked about under DEC by one operator and under base v2.5.1 by the next.
    /// </remarks>
    public Hl7Standard? Standard { get; init; }

    #endregion
}

/// <summary>
/// One analysis run's answer: the per-device timelines, the compliance rollup, and what the set spans.
/// </summary>
/// <param name="Devices">One timeline per device the set was grouped into.</param>
/// <param name="Compliance">The same findings the validator produces, rolled up over the whole set.</param>
/// <param name="TotalMessages">How many messages were analysed.</param>
/// <param name="FirstMessage">When the earliest message was sent, or null for an empty set.</param>
/// <param name="LastMessage">When the latest message was sent, or null for an empty set.</param>
/// <param name="TargetWarnings">
/// Parts of the requested conformance target this build could not honour, empty when it honoured all of them.
/// Here rather than on an API wrapper because the analyser is the component that was <em>told</em> a target: a
/// rollup measured against less than was asked for is otherwise indistinguishable from one that was not, which
/// is the same failure that put <c>Standard</c> on <c>AnalysisOptions</c> in the first place.
/// </param>
public sealed record AnalysisResult(
    IReadOnlyList<DeviceTimeline> Devices,
    ComplianceSummary Compliance,
    int TotalMessages,
    DateTimeOffset? FirstMessage,
    DateTimeOffset? LastMessage,
    IReadOnlyList<TargetWarning> TargetWarnings);

public sealed record DeviceTimeline(
    string DeviceKey,
    int MessageCount,
    DateTimeOffset First,
    DateTimeOffset Last,
    IReadOnlyDictionary<string, int> TypeBreakdown,
    IReadOnlyList<int> MessageIndices,
    GapReport Gaps,
    IReadOnlyList<MetricSummary> Metrics);

/// <summary>
/// What one device reported for one metric, on one scale.
/// </summary>
/// <remarks>
/// **A metric can yield more than one of these**, and that is the honest answer rather than a shortcoming: where
/// a trace states the same metric in units that cannot be converted between — a temperature in Celsius and one
/// in Fahrenheit, which UCUM defines by functions rather than factors — there is no single scale to put them on,
/// so each keeps its own. One summary per metric would have to invent a number.
/// <para>
/// Only **numeric, nomenclature-coded** observations are counted. A value in another coding system cannot be
/// grouped with these, and a non-numeric one has no minimum.
/// </para>
/// </remarks>
/// <param name="MetricCode">The nomenclature code from OBX-3, e.g. 151868.</param>
/// <param name="MetricName">Its reference id, e.g. <c>MDC_VOL_AWAY_TIDAL</c>, or the code where it has none.</param>
/// <param name="Unit">
/// The scale these values are stated in — a UCUM expression where the nomenclature publishes a usable one, and
/// the unit's reference id where it does not. A group labelled with a reference id is one nothing was converted
/// into, because there was no expression to convert with.
/// </param>
/// <param name="Count">How many observations are on this scale, after conversion.</param>
/// <param name="Min">The smallest, in <paramref name="Unit"/>.</param>
/// <param name="Max">The largest, in <paramref name="Unit"/>.</param>
/// <param name="Mean">Their arithmetic mean, in <paramref name="Unit"/>.</param>
public sealed record MetricSummary(
    int MetricCode,
    string MetricName,
    string Unit,
    int Count,
    decimal Min,
    decimal Max,
    decimal Mean);

/// <summary>
/// An unusually long silence, and which message it followed.
/// </summary>
/// <remarks>
/// <see cref="AfterDevicePosition"/> indexes <see cref="DeviceTimeline.MessageIndices"/>, **not** the source:
/// it is a position within this device's own time-ordered messages, so the message the gap followed is
/// <c>MessageIndices[AfterDevicePosition]</c> and the one that ended it is the next entry. It was called
/// <c>AfterIndex</c> and read by nothing, which made it one plausible misreading — feeding it straight to
/// <c>GET /api/templates/{id}/messages/{index}</c> — away from opening a real but wrong message.
/// </remarks>
public sealed record GapOutlier(int AfterDevicePosition, long GapMs, string Reason);

/// <summary>
/// Inter-message interval statistics for one device.
/// </summary>
/// <remarks>
/// <see cref="Empty"/> is what a device with fewer than two messages gets — and is **also** what a device whose
/// messages share a timestamp legitimately measures, since every gap really is 0ms. The two are
/// indistinguishable here by construction, so "no data" has to be decided from
/// <see cref="DeviceTimeline.MessageCount"/> rather than from anything on this record.
/// </remarks>
public sealed record GapReport(
    long MinMs,
    long MaxMs,
    double MeanMs,
    double MedianMs,
    double P95Ms,
    double P99Ms,
    double StdDevMs,
    long ModalIntervalMs,
    IReadOnlyList<GapOutlier> Outliers,
    int SuspectedMissingCount)
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public static readonly GapReport Empty =
        new(0, 0, 0, 0, 0, 0, 0, 0, [], 0);

    #endregion
}

public sealed record TypeCompliance(int Pass, int Fail);

public sealed record ComplianceSummary(
    int Pass,
    int Fail,
    IReadOnlyDictionary<string, TypeCompliance> ByMessageType,
    IReadOnlyDictionary<string, int> ViolationsByRule,
    IReadOnlyList<string> NonCompliantDevices);
