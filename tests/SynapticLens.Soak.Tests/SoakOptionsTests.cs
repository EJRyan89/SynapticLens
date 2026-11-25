namespace SynapticLens.Soak.Tests;

/// <summary>
/// The harness's command line. A flag it misread would run a soak that measured something other than what was
/// asked for, and the report would say so only in its parameters line.
/// </summary>
public class SoakOptionsTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void NoArgumentsIsAShortRunOfTheDefaults()
    {
        SoakOptions options = SoakOptions.Parse([]);

        Assert.Equal(2, options.Minutes);
        Assert.Equal(2, options.Streams);
        Assert.Equal(1, options.Receivers);
        Assert.Equal(50, options.RateHz);
        Assert.False(options.SlowClient);
        Assert.True(options.Validate);
        Assert.Null(options.CaptureCapacity);
    }

    [Fact]
    public void EveryFlagIsRead()
    {
        SoakOptions options = SoakOptions.Parse(
        [
            "--minutes", "30", "--streams", "8", "--receivers", "2", "--rate", "500.5", "--slow-client",
            "--no-validate", "--capture-capacity", "1000", "--out", "r.md", "--api", "a.exe",
        ]);

        Assert.Equal(30, options.Minutes);
        Assert.Equal(8, options.Streams);
        Assert.Equal(2, options.Receivers);
        Assert.Equal(500.5, options.RateHz);
        Assert.True(options.SlowClient);
        Assert.False(options.Validate);
        Assert.Equal(1000, options.CaptureCapacity);
        Assert.Equal("r.md", options.Out);
        Assert.Equal("a.exe", options.Api);
    }

    [Theory] // a misspelt flag, a missing value, and values that are not positive numbers
    [InlineData("--minuets", "5")]
    [InlineData("--streams")]
    [InlineData("--streams", "0")]
    [InlineData("--streams", "2.5")]
    [InlineData("--rate", "-1")]
    [InlineData("--rate", "fast")]
    [InlineData("--out")]
    public void AnythingItCannotReadIsRefused(params string[] args)
        => Assert.Throws<ArgumentException>(() => SoakOptions.Parse(args));

    [Fact]
    public void NumbersAreReadTheSameInEveryCulture()
    {
        System.Globalization.CultureInfo previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal(0.5, SoakOptions.Parse(["--minutes", "0.5"]).Minutes);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    #endregion
}
