using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

namespace SynapticLens.Soak;

/// <summary>
/// Renders a run as Markdown, laid out so a section can be pasted into <c>design.md</c> as a dated measurement.
/// </summary>
internal static class SoakReport
{
    #region Non-Public Data Members

    /// <summary>
    /// The share of a run treated as warm-up and left out of the growth slope: JIT, pools and the first fill of
    /// every buffer all happen early, and a slope over them reports start-up as a leak.
    /// </summary>
    private const double WarmUpShare = 0.25;

    private const int MaxSampleRows = 30;

    private static readonly TimeSpan JitterWarmUp = TimeSpan.FromSeconds(10);

    #endregion

    #region Non-Public Properties/Methods

    private static string F(double value)
        => value.ToString("F1", CultureInfo.InvariantCulture);

    #endregion

    #region Public Interface

    /// <summary>
    /// The growth slope, in MB per minute, of the samples after warm-up.
    /// </summary>
    public static double GrowthMbPerMinute(IReadOnlyList<Sample> samples, Func<Sample, double> value)
        => SoakStatistics.Slope(
            [.. samples.Skip((int)(samples.Count * WarmUpShare)).Select(s => (s.Elapsed.TotalMinutes, value(s)))]);

    /// <summary>
    /// Each acknowledgement code with its count, in ordinal order of the code: a code is an HL7 identifier, so
    /// two runs on machines with different cultures list it the same way.
    /// </summary>
    public static string AckCounts(IReadOnlyDictionary<string, long> ackCodes)
        => string.Join(
            ", ",
            ackCodes.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => string.Create(CultureInfo.InvariantCulture, $"{kv.Key} {kv.Value}")));

    public static string Render(
        SoakOptions options, IReadOnlyList<Sample> samples, FeedObserver fast, FeedObserver? slow, JsonArray streams,
        JsonNode? promoted)
    {
        StringBuilder md = new();
        CultureInfo inv = CultureInfo.InvariantCulture;
        md.AppendLine(inv, $"## Soak run, {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm} UTC");
        md.AppendLine();
        md.AppendLine(inv, $"- Machine: {Environment.ProcessorCount} logical CPUs, {RuntimeInformation.OSDescription}, {RuntimeInformation.FrameworkDescription}");
        md.AppendLine(inv, $"- Load: {options.Streams} stream(s) × {options.RateHz} Hz fixed-rate → {options.Receivers} receiver(s), MLLP over loopback, validation {(options.Validate ? "on" : "off")}{(options.SlowClient ? ", plus a stalled hub subscriber" : string.Empty)}");
        md.AppendLine(inv, $"- Ran {(samples.Count > 0 ? samples[^1].Elapsed.TotalMinutes : 0):F1} min of a requested {options.Minutes} min");
        int workers = samples.Count > 0 ? samples.Max(s => s.Workers) : 0;
        md.AppendLine(inv, $"- Streams ran {(workers > 0 ? $"in {workers} `Hl7.Worker` process(es)" : "in-process — no worker beside this Api, or every stream slower than the worker threshold")}");
        md.AppendLine();

        md.AppendLine("### Memory");
        md.AppendLine();
        if (samples.Count > 0)
        {
            md.AppendLine(inv, $"- Api private bytes: {F(samples[0].ApiPrivateMb)} MB at the first sample, {F(samples.Max(s => s.ApiPrivateMb))} MB peak, {F(samples[^1].ApiPrivateMb)} MB at the end; **{F(GrowthMbPerMinute(samples, s => s.ApiPrivateMb))} MB/min** after warm-up");
            md.AppendLine(inv, $"- Workers' private bytes: {F(samples.Max(s => s.WorkersPrivateMb))} MB peak across {samples.Max(s => s.Workers)} process(es); **{F(GrowthMbPerMinute(samples, s => s.WorkersPrivateMb))} MB/min** after warm-up");
        }

        md.AppendLine();
        md.AppendLine("### Delivery");
        md.AppendLine();
        long received = samples.Count > 0 ? samples[^1].Received : 0;
        md.AppendLine(inv, $"- Sends seen on the hub: {fast.SentItems}; messages the receivers counted: {received}");
        md.AppendLine(inv, $"- Acknowledgements: {AckCounts(fast.AckCodes)}");
        md.AppendLine(inv, $"- Streams at the end: {string.Join(", ", streams.Select(s => s!["status"]!.GetValue<string>()).GroupBy(x => x).Select(g => $"{g.Count()} {g.Key}"))}");
        if (slow is not null)
        {
            md.AppendLine(inv, $"- Stalled subscriber: {slow.SentItems + slow.ReceivedItems} items in {slow.Batches} batches delivered, {slow.DroppedItems} reported dropped (the fast one: {fast.DroppedItems}); connection {slow.ConnectionState} at the end");
        }

        if (promoted is not null)
        {
            md.AppendLine(inv, $"- Promoting the first receiver's capture: {promoted["messageCount"]} messages{(promoted["dropped"] is { } d ? $", {d} dropped as older than the capture held" : string.Empty)}");
        }

        md.AppendLine();
        md.AppendLine("### Send jitter (deviation of each gap from the period)");
        md.AppendLine();
        double period = 1000.0 / options.RateHz;
        md.AppendLine(inv, $"Period {F(period)} ms, so every gap is {(period >= 20 ? "in" : "outside")} the ≥ 20 ms range the timing promise targets. The first {JitterWarmUp.TotalSeconds:F0} s of each stream is left out: connecting and the first sends' JIT are start-up, not jitter.");
        md.AppendLine();
        md.AppendLine("| Stream | Gaps | p50 ms | p99 ms | max ms | drift ms/min |");
        md.AppendLine("|---|---:|---:|---:|---:|---:|");
        foreach ((string stream, DateTimeOffset[] sends) in fast.SendsByStream.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            DateTimeOffset settled = sends.Min() + JitterWarmUp;
            JitterSummary j = SoakStatistics.Jitter(sends.Where(t => t >= settled), period);
            md.AppendLine(inv, $"| `{stream}` | {j.Gaps} | {j.P50Ms:F2} | {j.P99Ms:F2} | {j.MaxMs:F2} | {j.DriftMsPerMinute:F2} |");
        }

        md.AppendLine();
        md.AppendLine("### Samples");
        md.AppendLine();
        md.AppendLine("| t | Api MB | Api working set MB | workers MB | received |");
        md.AppendLine("|---|---:|---:|---:|---:|");
        int every = Math.Max(1, (int)Math.Ceiling(samples.Count / (double)MaxSampleRows));
        foreach (Sample s in samples.Where((_, i) => i % every == 0 || i == samples.Count - 1))
        {
            md.AppendLine(inv, $"| {s.Elapsed:mm\\:ss} | {F(s.ApiPrivateMb)} | {F(s.ApiWorkingSetMb)} | {F(s.WorkersPrivateMb)} | {s.Received} |");
        }

        return md.ToString();
    }

    #endregion
}
