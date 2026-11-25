namespace SynapticLens.Hl7.Core.Tests;

public class ParseTsTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Theory] // each supported precision parses to the start of its period (pins the format list)
    [InlineData("2024", 2024, 1, 1, 0, 0, 0)]
    [InlineData("202403", 2024, 3, 1, 0, 0, 0)]
    [InlineData("20240304", 2024, 3, 4, 0, 0, 0)]
    [InlineData("2024030405", 2024, 3, 4, 5, 0, 0)]
    [InlineData("202403040506", 2024, 3, 4, 5, 6, 0)]
    [InlineData("20240304050607", 2024, 3, 4, 5, 6, 7)]
    public void ParsesEachSupportedPrecision(string ts, int y, int mo, int d, int h, int mi, int s)
        => Assert.Equal(new DateTimeOffset(y, mo, d, h, mi, s, TimeSpan.Zero), Hl7Parser.ParseTs(ts));

    [Fact]
    public void AppliesPositiveTimezoneOffset()
    {
        DateTimeOffset? r = Hl7Parser.ParseTs("20240101120000+0530");
        Assert.Equal(new TimeSpan(5, 30, 0), r!.Value.Offset);
        Assert.Equal(12, r.Value.Hour); // wall-clock time is kept as written
    }

    [Fact]
    public void AppliesNegativeTimezoneOffset()
    {
        DateTimeOffset? r = Hl7Parser.ParseTs("20240101120000-0430");
        Assert.Equal(new TimeSpan(-4, -30, 0), r!.Value.Offset);
    }

    [Fact]
    public void NoOffsetMeansUtc()
        => Assert.Equal(TimeSpan.Zero, Hl7Parser.ParseTs("20240101120000")!.Value.Offset);

    [Fact]
    public void DropsFractionalSeconds()
        => Assert.Equal(
            new DateTimeOffset(2024, 1, 1, 12, 0, 0, TimeSpan.Zero),
            Hl7Parser.ParseTs("20240101120000.75"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-date")]
    public void UnparseableTimestampsAreNull(string? ts)
        => Assert.Null(Hl7Parser.ParseTs(ts));

    #endregion
}
