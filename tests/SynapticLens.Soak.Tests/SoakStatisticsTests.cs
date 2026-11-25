namespace SynapticLens.Soak.Tests;

/// <summary>
/// The arithmetic a soak report is made of. A wrong slope or percentile would make a measurement written into
/// the design document say something the run did not show.
/// </summary>
public class SoakStatisticsTests
{
    #region Non-Public Data Members

    private static readonly DateTimeOffset T0 = new(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);

    #endregion

    #region Non-Public Properties/Methods

    private static DateTimeOffset At(double ms)
        => T0.AddTicks((long)(ms * TimeSpan.TicksPerMillisecond));

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void SendsExactlyOnThePeriodHaveNoJitterAndNoDrift()
    {
        JitterSummary j = SoakStatistics.Jitter([At(0), At(20), At(40), At(60)], periodMs: 20);

        Assert.Equal(new JitterSummary(3, 0, 0, 0, 0), j);
    }

    [Fact]
    public void JitterIsEachGapsDistanceFromThePeriodInEitherDirection()
    {
        // Gaps of 23, 17 and 20: deviations 3, 3 and 0. The late gap and the early one count alike.
        JitterSummary j = SoakStatistics.Jitter([At(0), At(23), At(40), At(60)], periodMs: 20);

        Assert.Equal(3, j.Gaps);
        Assert.Equal(3, j.P50Ms, 6);
        Assert.Equal(3, j.MaxMs, 6);
    }

    [Fact]
    public void DriftIsHowFastTheSendsFallBehindThePeriod()
    {
        // Every gap 20.1 ms against a 20 ms period: each gap is barely off, and the stream loses 0.1 ms every
        // 20.1 ms of wall time — 298.5 ms a minute.
        DateTimeOffset[] sends = [.. Enumerable.Range(0, 100).Select(i => At(i * 20.1))];

        JitterSummary j = SoakStatistics.Jitter(sends, periodMs: 20);

        Assert.Equal(0.1, j.MaxMs, 3);
        Assert.Equal(298.5, j.DriftMsPerMinute, 1);
    }

    [Fact]
    public void ALateFirstSendIsNotDrift()
    {
        // The first send is 15 ms late and every one after it is on time: one short gap, and no drift — the
        // stream keeps its rate. Anchored on the first send, drift would read -15 ms for the rest of the run.
        DateTimeOffset[] sends = [At(15), .. Enumerable.Range(1, 200).Select(i => At(i * 20.0))];

        JitterSummary j = SoakStatistics.Jitter(sends, periodMs: 20);

        Assert.Equal(0, j.DriftMsPerMinute, 3);
    }

    [Fact]
    public void SendsArriveInAnyOrderAndAreMeasuredInTimeOrder()
        => Assert.Equal(
            SoakStatistics.Jitter([At(0), At(20), At(40)], 20),
            SoakStatistics.Jitter([At(40), At(0), At(20)], 20));

    [Fact]
    public void FewerThanTwoSendsHaveNoGapsToMeasure()
        => Assert.Equal(new JitterSummary(0, 0, 0, 0, 0), SoakStatistics.Jitter([At(5)], 20));

    [Theory] // nearest rank over 1..10: p50 is the 5th value, p99 the 10th, p10 the 1st
    [InlineData(50, 5)]
    [InlineData(99, 10)]
    [InlineData(10, 1)]
    [InlineData(100, 10)]
    public void PercentileIsTheNearestRank(double percentile, double expected)
        => Assert.Equal(expected, SoakStatistics.Percentile([1, 2, 3, 4, 5, 6, 7, 8, 9, 10], percentile));

    [Fact]
    public void ThePercentileOfNothingIsZero()
        => Assert.Equal(0, SoakStatistics.Percentile([], 50));

    [Fact]
    public void SlopeIsTheLeastSquaresGrowthPerUnit()
        => Assert.Equal(2, SoakStatistics.Slope([(0, 10), (1, 12), (2, 14), (3, 16)]), 6);

    [Fact]
    public void SlopeIgnoresNoiseAroundAFlatLine()
        => Assert.Equal(0, SoakStatistics.Slope([(0, 10), (1, 12), (2, 10), (3, 12), (4, 12), (5, 10), (6, 12), (7, 10)]), 6);

    [Theory]
    [InlineData(new double[0])]
    [InlineData(new double[] { 5 })]
    public void SlopeOfTooFewPointsIsZero(double[] xs)
        => Assert.Equal(0, SoakStatistics.Slope([.. xs.Select(x => (x, x))]));

    [Fact]
    public void SlopeWithNoSpreadInTimeIsZeroRatherThanInfinite()
        => Assert.Equal(0, SoakStatistics.Slope([(1, 1), (1, 9)]));

    #endregion
}
