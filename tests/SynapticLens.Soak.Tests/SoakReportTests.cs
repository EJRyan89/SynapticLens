namespace SynapticLens.Soak.Tests;

/// <summary>
/// The parts of a soak report that do not need a live run. The report is pasted into the design document as a
/// dated measurement, so two runs must list the same thing the same way wherever they ran.
/// </summary>
public class SoakReportTests
{
    #region Test Methods

    [Fact]
    public void AckCountsListEachCodeInOrdinalOrder()
    {
        // "AE" before "Aa" is ordinal order: 'E' is 0x45 and 'a' is 0x61. A culture-aware sort compares
        // case-insensitively first and puts "Aa" ahead.
        Dictionary<string, long> codes = new() { ["CA"] = 3, ["Aa"] = 1, ["AE"] = 2, ["AA"] = 7 };

        Assert.Equal("AA 7, AE 2, Aa 1, CA 3", SoakReport.AckCounts(codes));
    }

    [Fact]
    public void NoAcknowledgementsListNothing()
        => Assert.Equal(string.Empty, SoakReport.AckCounts(new Dictionary<string, long>()));

    #endregion
}
