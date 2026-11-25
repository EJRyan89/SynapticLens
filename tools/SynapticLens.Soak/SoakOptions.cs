using System.Globalization;

namespace SynapticLens.Soak;

/// <summary>
/// What one soak run drives, and for how long.
/// </summary>
/// <remarks>
/// The defaults make a short run — enough to see the harness work, not enough to measure a trend. A measurement
/// worth recording is tens of minutes; see <c>docs/reference/commands.md</c>.
/// </remarks>
internal sealed record SoakOptions
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    private static T Parsed<T>(string flag, string? value, Func<string, T?> parse)
        where T : struct
        => value is not null && parse(value) is T parsed
            ? parsed
            : throw new ArgumentException($"{flag} needs a value it can read, got '{value ?? "nothing"}'.");

    #endregion

    #region Public Interface

    public double Minutes { get; init; } = 2;

    public int Streams { get; init; } = 2;

    public int Receivers { get; init; } = 1;

    public double RateHz { get; init; } = 50;

    /// <summary>
    /// Adds a second hub subscriber whose handler stalls, so the run shows what a lagging renderer costs the Api.
    /// </summary>
    public bool SlowClient { get; init; }

    /// <summary>
    /// Whether receivers validate what arrives and streams validate the acknowledgements they read back — the
    /// per-message cost a realistic soak pays.
    /// </summary>
    public bool Validate { get; init; } = true;

    /// <summary>
    /// Messages per receiver kept in memory, or null for the Api's default.
    /// </summary>
    public int? CaptureCapacity { get; init; }

    public string? Out { get; init; }

    /// <summary>
    /// The Api to launch; found in the build output when omitted.
    /// </summary>
    public string? Api { get; init; }

    public TimeSpan SampleInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Reads the command line. Unknown flags are refused rather than ignored, so a misspelt option cannot run a
    /// soak that measures something other than what was asked for.
    /// </summary>
    public static SoakOptions Parse(IReadOnlyList<string> args)
    {
        SoakOptions options = new();
        for (int i = 0; i < args.Count; i++)
        {
            string flag = args[i];
            string? Next() => i + 1 < args.Count ? args[++i] : null;
            static double? Number(string s)
                => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && d > 0
                    ? d
                    : null;
            static int? Count(string s)
                => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n > 0 ? n : null;

            options = flag switch
            {
                "--minutes" => options with { Minutes = Parsed(flag, Next(), Number) },
                "--streams" => options with { Streams = Parsed(flag, Next(), Count) },
                "--receivers" => options with { Receivers = Parsed(flag, Next(), Count) },
                "--rate" => options with { RateHz = Parsed(flag, Next(), Number) },
                "--capture-capacity" => options with { CaptureCapacity = Parsed(flag, Next(), Count) },
                "--slow-client" => options with { SlowClient = true },
                "--no-validate" => options with { Validate = false },
                "--out" => options with { Out = Next() ?? throw new ArgumentException("--out needs a path.") },
                "--api" => options with { Api = Next() ?? throw new ArgumentException("--api needs a path.") },
                _ => throw new ArgumentException($"Unknown option '{flag}'."),
            };
        }

        return options;
    }

    #endregion
}
