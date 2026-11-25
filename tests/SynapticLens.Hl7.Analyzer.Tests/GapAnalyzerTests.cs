using SynapticLens.Hl7.Analyzer.Models;
using SynapticLens.Hl7.Analyzer.Tests.Common;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Analyzer.Tests;

/// <summary>
/// Interval statistics over consecutive messages from one device, and the outliers they must not average away.
/// </summary>
public class GapAnalyzerTests
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();

    #endregion

    #region Non-Public Properties/Methods

    private List<ParsedMessage> ParseOrdered(string content)
        => [.. _parser.ParseFile(content).OrderBy(m => m.StartTime)];

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void GapStatisticsMeasureTheIntervalsBetweenConsecutiveMessages()
    {
        // Ten messages exactly one second apart -> nine 1000ms gaps, so every statistic is 1000.
        string content = string.Concat(
            Enumerable.Range(0, 10).Select(i => AnalyzerFixtures.Oru("Dev", $"202401011200{i:D2}")));

        GapReport report = new GapAnalyzer().Analyze(ParseOrdered(content), new AnalysisOptions());

        Assert.Equal(1000, report.MinMs);
        Assert.Equal(1000, report.MaxMs);
        Assert.Equal(1000, report.MeanMs);
        Assert.Equal(1000, report.MedianMs);
        Assert.Equal(1000, report.P95Ms);
        Assert.Empty(report.Outliers); // perfectly regular traffic has no outliers
    }

    /// <summary>
    /// The interval suspected-missing counts against, reported rather than left implicit.
    /// </summary>
    /// <remarks>
    /// <c>SuspectedMissingCount</c> divides every gap by this and counts the k≥2 multiples, so a device that is
    /// not periodic gets a number computed against an interval that means nothing. Reporting it is what lets a
    /// reader see the premise and reject it; the alternative was inventing a periodicity threshold, which would
    /// have been a magic number nothing sourced.
    /// </remarks>
    [Fact]
    public void TheIntervalSuspectedMissingAssumesIsReported()
    {
        string content = string.Concat(
            Enumerable.Range(0, 10).Select(i => AnalyzerFixtures.Oru("Dev", $"202401011200{i:D2}")));

        GapReport report = new GapAnalyzer().Analyze(ParseOrdered(content), new AnalysisOptions());

        Assert.Equal(1000, report.ModalIntervalMs);
    }

    /// <summary>
    /// Jitter buckets to the nearest 10ms, so near-identical intervals agree on one modal value.
    /// </summary>
    [Fact]
    public void NearIdenticalIntervalsShareAModalValue()
    {
        // 1000, 1003, 1000, 1004ms apart — four gaps that all bucket to 1000 despite three distinct values.
        string content = string.Concat(new[]
        {
            "20240101120000.000", "20240101120001.000", "20240101120002.003",
            "20240101120003.003", "20240101120004.007",
        }.Select(t => AnalyzerFixtures.Oru("Dev", t)));

        GapReport report = new GapAnalyzer().Analyze(ParseOrdered(content), new AnalysisOptions());

        Assert.Equal(1000, report.ModalIntervalMs);
    }

    [Fact]
    public void ADeviceWithASingleMessageReportsNoGapsRatherThanInventingThem()
        => Assert.Equal(
            GapReport.Empty,
            new GapAnalyzer().Analyze(
                _parser.ParseFile(AnalyzerFixtures.Oru("Dev", "20240101120000")), new AnalysisOptions()));

    /// <summary>
    /// A device whose messages share a timestamp reports the same all-zero report as a device with one message.
    /// </summary>
    /// <remarks>
    /// Pinned because it is a **collision, not a bug**: every gap really is 0ms, so the numbers are correct, and
    /// they are also exactly <c>GapReport.Empty</c>. MSH-7 is second-precision, so anything sending faster than
    /// 1/s lands here routinely. Consumers therefore cannot read "no data" off the report's own values — the
    /// message count is the only thing that separates the two, which is why the timing view discriminates on it.
    ///
    /// Asserted value by value rather than with <c>Assert.Equal(GapReport.Empty, report)</c>: the record's
    /// generated equality compares <c>Outliers</c> by reference, so that form passes only for the literal
    /// <c>Empty</c> instance and would say nothing about a separately-computed report that happens to match.
    /// </remarks>
    [Fact]
    public void MessagesSharingATimestampAreIndistinguishableFromNoDataAtAll()
    {
        string content = string.Concat(
            Enumerable.Repeat(AnalyzerFixtures.Oru("Dev", "20240101120000"), 5));

        GapReport report = new GapAnalyzer().Analyze(ParseOrdered(content), new AnalysisOptions());

        Assert.Equal(0, report.MinMs);
        Assert.Equal(0, report.MaxMs);
        Assert.Equal(0, report.MeanMs);
        Assert.Equal(0, report.MedianMs);
        Assert.Equal(0, report.StdDevMs);
        Assert.Equal(0, report.ModalIntervalMs);
        Assert.Empty(report.Outliers);
        Assert.Equal(0, report.SuspectedMissingCount);
    }

    [Fact]
    public void AGapBeyondTheThresholdIsFlaggedRatherThanAveragedAway()
    {
        // Regular one-second traffic, then a ~16-minute silence.
        string content = string.Concat(new[]
        {
            "20240101120000", "20240101120001", "20240101120002",
            "20240101120003", "20240101120004", "20240101120005", "20240101121645",
        }.Select(t => AnalyzerFixtures.Oru("Dev", t)));

        GapReport report = new GapAnalyzer().Analyze(
            ParseOrdered(content), new AnalysisOptions { AbsoluteOutlierMs = 5000 });

        GapOutlier outlier = Assert.Single(report.Outliers);
        Assert.True(outlier.GapMs > 5000, "the silence should be reported as exceeding the threshold");
    }

    #endregion
}
