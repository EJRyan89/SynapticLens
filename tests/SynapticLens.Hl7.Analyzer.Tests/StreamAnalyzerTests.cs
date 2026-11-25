using SynapticLens.Hl7.Analyzer.Models;
using SynapticLens.Hl7.Analyzer.Tests.Common;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Analyzer.Tests;

/// <summary>
/// <see cref="StreamAnalyzer"/> composition — that the façade assembles the device, gap and compliance parts
/// into one result. The parts themselves are covered by <see cref="DeviceTrackerTests"/>,
/// <see cref="GapAnalyzerTests"/> and <see cref="ComplianceReporterTests"/>; this covers the wiring they
/// deliberately don't reach through.
/// </summary>
/// <remarks>
/// Those three are unit tests rather than conformance tests: nothing outside this repo mandates how gaps are
/// averaged or what counts as a compliant device — they are the analyser's own behaviour — so the analyser's
/// coverage belongs in its own project rather than a suite away.
/// </remarks>
public class StreamAnalyzerTests
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// An outlier names a position in its own device's ordered messages, which resolves through
    /// <see cref="DeviceTimeline.MessageIndices"/> to a position in the source.
    /// </summary>
    /// <remarks>
    /// The composition is the only level this can be checked at: <see cref="GapAnalyzer"/> sees one device's
    /// messages and cannot know what they are numbered in the file, so it cannot get the resolution wrong or
    /// right. Two devices are interleaved here precisely so the two numbers differ — with one device the
    /// position and the source index coincide, and a consumer that skipped the resolution entirely would pass.
    /// </remarks>
    [Fact]
    public void AnOutlierResolvesThroughTheDeviceTimelineToTheMessageItFollowed()
    {
        // Source order: 0 DEVA, 1 DEVB, 2 DEVA, 3 DEVB, 4 DEVA. DEVA's gap 1 -> 2 is one second; 2 -> 4 is an
        // hour, so the outlier sits at DEVA's device position 1, whose source index is 2.
        string content = string.Concat(
            AnalyzerFixtures.Oru("DEVA", "20240101120000"),
            AnalyzerFixtures.Oru("DEVB", "20240101120000"),
            AnalyzerFixtures.Oru("DEVA", "20240101120001"),
            AnalyzerFixtures.Oru("DEVB", "20240101120001"),
            AnalyzerFixtures.Oru("DEVA", "20240101130001"));

        AnalysisResult result = new StreamAnalyzer().Analyze(
            _parser.ParseFile(content), new AnalysisOptions { AbsoluteOutlierMs = 5000 });

        DeviceTimeline deva = result.Devices.Single(d => d.DeviceKey == "DEVA|Fac");
        GapOutlier outlier = Assert.Single(deva.Gaps.Outliers);

        Assert.Equal(1, outlier.AfterDevicePosition);
        Assert.Equal(2, deva.MessageIndices[outlier.AfterDevicePosition]);
        // And the position is not itself a source index — the distinction the resolution exists for.
        Assert.NotEqual(deva.MessageIndices[outlier.AfterDevicePosition], outlier.AfterDevicePosition);
    }

    [Fact]
    public void ComposesDevicesGapsAndComplianceIntoOneResult()
    {
        IReadOnlyList<ParsedMessage> msgs = _parser.ParseFile(
            AnalyzerFixtures.Oru("DeviceA", "20240101120000")
            + AnalyzerFixtures.Oru("DeviceB", "20240101120010"));

        AnalysisResult result = new StreamAnalyzer().Analyze(msgs, new AnalysisOptions { Standard = Targets.ItiCommonV26 });

        Assert.Equal(2, result.TotalMessages);
        Assert.Equal(2, result.Devices.Count);
        Assert.Equal(new DateTimeOffset(2024, 1, 1, 12, 0, 0, TimeSpan.Zero), result.FirstMessage);
        Assert.Equal(2, result.Compliance.Pass);
    }

    #endregion
}
