using SynapticLens.Hl7.Analyzer.Tests.Common;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Analyzer.Tests;

/// <summary>
/// Grouping captured traffic by the device that sent it.
/// </summary>
public class DeviceTrackerTests
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void TrafficIsGroupedByTheSendingDevice()
    {
        IReadOnlyList<(string DeviceKey, List<ParsedMessage> Messages)> groups = new DeviceTracker().Group(
            _parser.ParseFile(
                AnalyzerFixtures.Oru("DeviceA", "20240101120000")
                + AnalyzerFixtures.Oru("DeviceB", "20240101120005")
                + AnalyzerFixtures.Oru("DeviceA", "20240101120010")));

        Assert.Equal(2, groups.Count); // two distinct senders
        Assert.Equal(2, groups.Single(g => g.DeviceKey.StartsWith("DeviceA", StringComparison.Ordinal)).Messages.Count);
        Assert.Single(groups.Single(g => g.DeviceKey.StartsWith("DeviceB", StringComparison.Ordinal)).Messages);
    }

    #endregion
}
