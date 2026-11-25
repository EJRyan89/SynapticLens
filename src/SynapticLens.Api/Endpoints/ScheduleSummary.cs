using SynapticLens.Core.Models;

namespace SynapticLens.Api.Endpoints;

/// <summary>
/// Summary of a built send schedule: cycle duration, gap metrics, minimum interval, and timing warnings.
/// </summary>
public sealed record ScheduleSummary(
    long CycleDurationMs,
    long MaxGapMs,
    long WrapGapMs,
    int CappedCount,
    long MinIntervalMs,
    IReadOnlyList<TimingWarning> Warnings);
