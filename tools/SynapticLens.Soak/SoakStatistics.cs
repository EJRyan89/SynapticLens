namespace SynapticLens.Soak;

/// <summary>
/// How far one stream's sends strayed from its period.
/// </summary>
/// <param name="Gaps">How many inter-send gaps were measured.</param>
/// <param name="P50Ms">Median absolute deviation of a gap from the period.</param>
/// <param name="P99Ms">99th-percentile absolute deviation.</param>
/// <param name="MaxMs">Largest absolute deviation.</param>
/// <param name="DriftMsPerMinute">
/// How fast the sends fall behind (positive) or run ahead of (negative) the period. Gap jitter can be small while
/// this is not, if every gap is late by the same little; drift correction exists to keep it at zero. Measured
/// between the median lateness of the first and last tenth of the sends, so neither a late first send nor one
/// stalled send near the end moves it.
/// </param>
internal sealed record JitterSummary(int Gaps, double P50Ms, double P99Ms, double MaxMs, double DriftMsPerMinute);

/// <summary>
/// The arithmetic a soak report is made of, kept apart from the processes and sockets so it can be tested.
/// </summary>
internal static class SoakStatistics
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    private static double Median(IEnumerable<double> values)
    {
        double[] sorted = [.. values.Order()];
        return sorted.Length % 2 == 1
            ? sorted[sorted.Length / 2]
            : (sorted[(sorted.Length / 2) - 1] + sorted[sorted.Length / 2]) / 2;
    }

    /// <summary>
    /// The rate at which sends fall behind the period, in milliseconds per minute: the median lateness of the last
    /// tenth of the sends against that of the first tenth, over the time between them.
    /// </summary>
    private static double DriftPerMinute(DateTimeOffset[] ordered, double periodMs)
    {
        double[] since = [.. ordered.Select(t => (t - ordered[0]).TotalMilliseconds)];
        double[] lateness = [.. since.Select((ms, i) => ms - (i * periodMs))];
        int tenth = Math.Max(1, ordered.Length / 10);
        double span = Median(since[^tenth..]) - Median(since[..tenth]);
        return span <= 0
            ? 0
            : (Median(lateness[^tenth..]) - Median(lateness[..tenth])) / span * 60_000;
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// The nearest-rank percentile of <paramref name="sorted"/>, which must be in ascending order.
    /// </summary>
    public static double Percentile(IReadOnlyList<double> sorted, double percentile)
    {
        if (sorted.Count == 0)
        {
            return 0;
        }

        int rank = (int)Math.Ceiling(percentile / 100.0 * sorted.Count);
        return sorted[Math.Clamp(rank - 1, 0, sorted.Count - 1)];
    }

    /// <summary>
    /// Jitter of a fixed-rate stream: each gap between consecutive sends against the period, as the timing
    /// promise states it, and the cumulative drift of the last send.
    /// </summary>
    /// <param name="sendTimes">The stream's send instants, in any order.</param>
    /// <param name="periodMs">The period the stream was scheduled at.</param>
    public static JitterSummary Jitter(IEnumerable<DateTimeOffset> sendTimes, double periodMs)
    {
        DateTimeOffset[] ordered = [.. sendTimes.Order()];
        if (ordered.Length < 2)
        {
            return new JitterSummary(0, 0, 0, 0, 0);
        }

        double[] deviations =
        [
            .. ordered.Skip(1)
                .Select((t, i) => Math.Abs((t - ordered[i]).TotalMilliseconds - periodMs))
                .Order(),
        ];
        return new JitterSummary(
            deviations.Length, Percentile(deviations, 50), Percentile(deviations, 99), deviations[^1],
            DriftPerMinute(ordered, periodMs));
    }

    /// <summary>
    /// The least-squares slope of <paramref name="series"/>, in value per unit of x — how fast memory grows once
    /// the run has warmed up. Zero for fewer than two points or no spread in x.
    /// </summary>
    public static double Slope(IReadOnlyList<(double X, double Y)> series)
    {
        if (series.Count < 2)
        {
            return 0;
        }

        double meanX = series.Average(p => p.X);
        double meanY = series.Average(p => p.Y);
        double spread = series.Sum(p => (p.X - meanX) * (p.X - meanX));
        return spread == 0 ? 0 : series.Sum(p => (p.X - meanX) * (p.Y - meanY)) / spread;
    }

    #endregion
}
