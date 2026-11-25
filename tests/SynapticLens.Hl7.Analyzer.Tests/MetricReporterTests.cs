using SynapticLens.Hl7.Analyzer.Models;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Analyzer.Tests;

/// <summary>
/// What a device's numeric observations summarise to, and when they refuse to summarise onto one scale.
/// </summary>
/// <remarks>
/// Real message text rather than hand-built <see cref="ParsedMessage"/> values, because the reading is a walk
/// through OBX components and a fixture that skips the parser would not exercise it — the codes here
/// (151868 tidal volume in 263762 millilitres and 263744 litres, 188424 oral temperature in Celsius and
/// Fahrenheit, and 268576 decibels as a unit that still will not convert) are the nomenclature's own.
/// </remarks>
public class MetricReporterTests
{
    #region Non-Public Properties/Methods

    private static IReadOnlyList<ParsedMessage> Parse(params string[] observations)
    {
        string message =
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01|M1|P|2.6\r"
            + "OBR|1||||||20240101120000\r"
            + string.Join("\r", observations) + "\r";
        return new Hl7Parser().ParseFile(message);
    }

    private static string Obx(int index, string value, string unit)
        => $"OBX|{index}|NM|151868^MDC_VOL_AWAY_TIDAL^MDC|1.0.0.1|{value}|{unit}";

    #endregion

    #region Test Methods

    [Fact]
    public void ObservationsInOneUnitAreSummarisedAsThatUnit()
    {
        MetricSummary summary = Assert.Single(new MetricReporter().Report(Parse(
            Obx(1, "300", "263762^MDC_DIM_MILLI_L^MDC"),
            Obx(2, "400", "263762^MDC_DIM_MILLI_L^MDC"),
            Obx(3, "500", "263762^MDC_DIM_MILLI_L^MDC"))));

        Assert.Equal(151868, summary.MetricCode);
        Assert.Equal("MDC_VOL_AWAY_TIDAL", summary.MetricName);
        Assert.Equal("mL", summary.Unit);
        Assert.Equal(3, summary.Count);
        Assert.Equal(300m, summary.Min);
        Assert.Equal(500m, summary.Max);
        Assert.Equal(400m, summary.Mean);
    }

    /// <summary>
    /// Commensurable units fold onto the scale most of the observations already use.
    /// </summary>
    /// <remarks>
    /// The point of the whole feature: a trace that states one metric in millilitres and litres is one
    /// measurement, and reporting it as two would be an artefact of the sender rather than of the data. The
    /// target is the larger group, so the common case converts nothing — here the two millilitre readings win
    /// and the single litre reading is brought to them.
    /// </remarks>
    [Fact]
    public void CommensurableUnitsFoldOntoTheCommonestScale()
    {
        MetricSummary summary = Assert.Single(new MetricReporter().Report(Parse(
            Obx(1, "300", "263762^MDC_DIM_MILLI_L^MDC"),
            Obx(2, "500", "263762^MDC_DIM_MILLI_L^MDC"),
            Obx(3, "1", "263744^MDC_DIM_L^MDC"))));

        Assert.Equal("mL", summary.Unit);
        Assert.Equal(3, summary.Count);
        Assert.Equal(300m, summary.Min);
        Assert.Equal(1000m, summary.Max);  // the litre, brought onto the millilitre scale
    }

    /// <summary>
    /// The two temperature scales are folded onto one, and the aggregates are right across the offset.
    /// </summary>
    /// <remarks>
    /// Celsius and Fahrenheit are the case a reader most expects to be merged, and this is where the merge is
    /// actually observable — <c>UcumUnits</c> can convert them and still report two groups if the fold reaches
    /// for a factor. **The aggregates are what carry the claim**, not the count: a conversion with an offset is
    /// only sound because `TryBring` converts each reading before `Min`, `Max` and `Mean` are taken over the
    /// results. Were the reporter ever changed to scale a summary instead, this mean would be wrong while the
    /// group count stayed right.
    /// <para>
    /// The Fahrenheit bucket is the target because the two are the same size and its unit code is the lower, so
    /// 37 °C arrives as exactly 98.6 °F and the mean of that with 99 is 98.8.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheTwoTemperatureScalesAreFoldedOntoOne()
    {
        IReadOnlyList<MetricSummary> summaries = new MetricReporter().Report(Parse(
            "OBX|1|NM|188424^MDC_TEMP_ORAL^MDC|1.0.0.1|37|268192^MDC_DIM_DEGC^MDC",
            "OBX|2|NM|188424^MDC_TEMP_ORAL^MDC|1.0.0.2|99|266560^MDC_DIM_FAHR^MDC"));

        MetricSummary summary = Assert.Single(summaries);
        Assert.Equal("[degF]", summary.Unit);
        Assert.Equal(2, summary.Count);
        Assert.Equal(98.6m, summary.Min);   // 37 °C, brought onto the Fahrenheit scale
        Assert.Equal(99m, summary.Max);
        Assert.Equal(98.8m, summary.Mean);
    }

    /// <summary>
    /// A logarithmic unit still keeps its own scale, however capable the converter has become.
    /// </summary>
    /// <remarks>
    /// The guard on the temperature exception above: admitting <c>Cel</c> and <c>[degF]</c> must not admit the
    /// other five units UCUM defines by a function. A decibel has no usable UCUM spelling here, so it is
    /// labelled by its reference id and merges with nothing — which is the correct report, because a mean of two
    /// decibel readings taken linearly is not a decibel.
    /// </remarks>
    [Fact]
    public void ALogarithmicUnitIsStillReportedSeparately()
    {
        IReadOnlyList<MetricSummary> summaries = new MetricReporter().Report(Parse(
            "OBX|1|NM|188424^MDC_TEMP_ORAL^MDC|1.0.0.1|37|268192^MDC_DIM_DEGC^MDC",
            "OBX|2|NM|188424^MDC_TEMP_ORAL^MDC|1.0.0.2|5|268576^MDC_DIM_DECIBEL^MDC"));

        Assert.Equal(2, summaries.Count);
        Assert.All(summaries, s => Assert.Equal(1, s.Count));
        Assert.Contains(summaries, s => s.Unit == "Cel");
        Assert.Contains(summaries, s => s.Unit == "MDC_DIM_DECIBEL");
    }

    /// <summary>
    /// Two units that both have UCUM spellings but no conversion between them also stay apart.
    /// </summary>
    /// <remarks>
    /// A different refusal from the temperature case above, and it took a plant to notice they were different:
    /// there the units have no usable spelling at all, so the fold declines before it converts anything. Here
    /// both spell fine — <c>mL</c> and <c>kg</c> — and the engine refuses because the dimensions do not match.
    /// A trace stating one metric in a volume and a mass is malformed, which is the point: the reporter's job is
    /// to describe it rather than to average across the mistake.
    /// <para>
    /// Without this the inner refusal was reachable only in production, and a plant that pooled its readings
    /// passed every test.
    /// </para>
    /// </remarks>
    [Fact]
    public void UnitsOfDifferentDimensionsAreReportedSeparately()
    {
        IReadOnlyList<MetricSummary> summaries = new MetricReporter().Report(Parse(
            Obx(1, "300", "263762^MDC_DIM_MILLI_L^MDC"),
            Obx(2, "2", "263875^MDC_DIM_KILO_G^MDC")));

        Assert.Equal(2, summaries.Count);
        Assert.Contains(summaries, s => s.Unit == "mL" && s.Count == 1);
        Assert.Contains(summaries, s => s.Unit == "kg" && s.Count == 1);
    }

    [Fact]
    public void AnObservationCodedInAnotherSystemIsNotCounted()
        => Assert.Empty(new MetricReporter().Report(Parse(
            "OBX|1|NM|8867-4^Heart rate^LN|1.0.0.1|72|/min^/min^UCUM")));

    /// <summary>
    /// A value that is not a number is skipped rather than counted as zero.
    /// </summary>
    /// <remarks>
    /// OBX-5 carries coded values and text as well as numbers, and a set of those has no minimum. Counting them
    /// as zero would be worse than omitting them: it moves a mean toward a value nothing reported.
    /// </remarks>
    [Fact]
    public void ANonNumericValueIsSkipped()
    {
        MetricSummary summary = Assert.Single(new MetricReporter().Report(Parse(
            Obx(1, "300", "263762^MDC_DIM_MILLI_L^MDC"),
            Obx(2, "ABSENT", "263762^MDC_DIM_MILLI_L^MDC"))));

        Assert.Equal(1, summary.Count);
        Assert.Equal(300m, summary.Min);
    }

    [Fact]
    public void ASetWithNoNumericObservationsSummarisesToNothing()
        => Assert.Empty(new MetricReporter().Report(Parse("OBX|1|ST|151868^MDC_VOL_AWAY_TIDAL^MDC|1.0.0.1|text|")));

    #endregion
}
