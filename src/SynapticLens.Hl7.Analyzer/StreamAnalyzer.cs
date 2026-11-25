using SynapticLens.Hl7.Analyzer.Models;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Analyzer;

/// <summary>
/// Top-level analysis orchestrator. Synchronous, read-only, in-process — composes device tracking,
/// gap analysis, and compliance reporting over a parsed message set.
/// </summary>
public class StreamAnalyzer
{
    #region Non-Public Data Members

    private readonly DeviceTracker _devices;
    private readonly GapAnalyzer _gaps;
    private readonly ComplianceReporter _compliance;
    private readonly MetricReporter _metrics;

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public StreamAnalyzer(DeviceTracker? devices = null, GapAnalyzer? gaps = null, ComplianceReporter? compliance = null,
        MetricReporter? metrics = null)
    {
        _devices = devices ?? new DeviceTracker();
        _gaps = gaps ?? new GapAnalyzer();
        _compliance = compliance ?? new ComplianceReporter();
        _metrics = metrics ?? new MetricReporter();
    }

    public AnalysisResult Analyze(IReadOnlyList<ParsedMessage> messages, AnalysisOptions? options = null)
    {
        options ??= new AnalysisOptions();

        List<DeviceTimeline> timelines = [];
        foreach ((string key, List<ParsedMessage> msgs) in _devices.Group(messages, options.IncludeLocationInDeviceKey))
        {
            Dictionary<string, int> breakdown = msgs.GroupBy(m => m.MsgType)
                .ToDictionary(g => g.Key, g => g.Count());
            timelines.Add(new DeviceTimeline(
                DeviceKey: key,
                MessageCount: msgs.Count,
                First: msgs[0].StartTime,
                Last: msgs[^1].StartTime,
                TypeBreakdown: breakdown,
                MessageIndices: [.. msgs.Select(m => m.Index)],
                Gaps: _gaps.Analyze(msgs, options),
                Metrics: _metrics.Report(msgs)));
        }

        ComplianceSummary compliance =
            _compliance.Report(messages, options.Standard, options.IncludeLocationInDeviceKey);

        DateTimeOffset? first = messages.Count > 0 ? messages.Min(m => m.StartTime) : null;
        DateTimeOffset? last = messages.Count > 0 ? messages.Max(m => m.StartTime) : null;

        // Resolved the same way the reporter resolves it, so the shortfall reported describes the target the
        // rollup above was actually measured against — an unstated target is the default, which is all-known.
        IReadOnlyList<TargetWarning> targetWarnings =
            (options.Standard ?? Hl7Standard.Default).TargetWarnings();

        return new AnalysisResult(timelines, compliance, messages.Count, first, last, targetWarnings);
    }

    #endregion
}
