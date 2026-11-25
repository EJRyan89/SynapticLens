using SynapticLens.Hl7.Analyzer.Models;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Analyzer;

/// <summary>
/// Computes inter-message interval statistics and flags outliers / suspected missing messages for one device.
/// </summary>
public class GapAnalyzer
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// For a roughly-periodic device, a gap that is ~k× the modal interval suggests k-1 dropped messages.
    /// </summary>
    private static int CountSuspectedMissing(long[] gaps, long modal)
    {
        if (modal <= 0)
        {
            return 0;
        }

        int missing = 0;
        foreach (long g in gaps)
        {
            double ratio = (double)g / modal;
            double nearest = Math.Round(ratio);
            if (nearest >= 2 && Math.Abs(ratio - nearest) < 0.15)
            {
                missing += (int)nearest - 1;
            }
        }
        return missing;
    }

    private static long Mode(long[] values)
        // Bucket to nearest 10ms to tolerate jitter, then take the most common bucket.
        => values
            .GroupBy(v => (v + 5) / 10 * 10)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key)
            .Select(g => g.Key)
            .FirstOrDefault();

    private static double Percentile(long[] sorted, double p)
    {
        if (sorted.Length == 0)
        {
            return 0;
        }

        if (sorted.Length == 1)
        {
            return sorted[0];
        }

        double rank = p / 100.0 * (sorted.Length - 1);
        int lo = (int)Math.Floor(rank);
        int hi = (int)Math.Ceiling(rank);
        if (lo == hi)
        {
            return sorted[lo];
        }

        double frac = rank - lo;
        return sorted[lo] + (frac * (sorted[hi] - sorted[lo]));
    }

    #endregion

    #region Public Interface

    public GapReport Analyze(IReadOnlyList<ParsedMessage> orderedMessages, AnalysisOptions options)
    {
        if (orderedMessages.Count < 2)
        {
            return GapReport.Empty;
        }

        long[] gaps = new long[orderedMessages.Count - 1];
        for (int i = 1; i < orderedMessages.Count; i++)
        {
            gaps[i - 1] = (long)(orderedMessages[i].StartTime - orderedMessages[i - 1].StartTime).TotalMilliseconds;
        }

        long[] sorted = [.. gaps.OrderBy(g => g)];
        double mean = gaps.Average();
        double variance = gaps.Sum(g => (g - mean) * (g - mean)) / gaps.Length;
        double stdDev = Math.Sqrt(variance);
        double threshold = mean + (options.OutlierStdDevK * stdDev);

        List<GapOutlier> outliers = [];
        for (int i = 0; i < gaps.Length; i++)
        {
            if (stdDev > 0 && gaps[i] > threshold)
            {
                outliers.Add(new GapOutlier(AfterDevicePosition: i, gaps[i], $"gap {gaps[i]}ms > mean+{options.OutlierStdDevK}σ ({threshold:F0}ms)"));
            }
            else if (options.AbsoluteOutlierMs is { } abs && gaps[i] > abs)
            {
                outliers.Add(new GapOutlier(AfterDevicePosition: i, gaps[i], $"gap {gaps[i]}ms > {abs}ms threshold"));
            }
        }

        // Computed once and reported, not just consumed: it is the premise suspected-missing rests on, and a
        // reader who cannot see it cannot tell a real count from one measured against a meaningless interval.
        long modal = Mode(gaps);

        return new GapReport(
            MinMs: sorted[0],
            MaxMs: sorted[^1],
            MeanMs: mean,
            MedianMs: Percentile(sorted, 50),
            P95Ms: Percentile(sorted, 95),
            P99Ms: Percentile(sorted, 99),
            StdDevMs: stdDev,
            ModalIntervalMs: modal,
            Outliers: outliers,
            SuspectedMissingCount: CountSuspectedMissing(gaps, modal));
    }

    #endregion
}
