namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// What <see cref="UcumUnits"/> converts, and — the half that carries the weight — what it declines to.
/// </summary>
/// <remarks>
/// The refusals are the point. A converter that answers for everything answers wrongly for the units UCUM
/// defines by a function, and a wrong magnitude is worse than an absent one: it is indistinguishable from a
/// real reading. Each refusal below names why it is one.
/// </remarks>
public class UcumUnitsTests
{
    #region Test Methods

    [Theory]
    [InlineData(350, "mL", "L", 0.35)]
    [InlineData(1, "L", "mL", 1000)]
    [InlineData(1000, "g", "kg", 1)]
    public void ACommensurableUnitConverts(decimal value, string from, string to, decimal expected)
    {
        Assert.True(UcumUnits.TryConvert(value, from, to, out decimal converted));
        Assert.Equal(expected, converted);
    }

    /// <summary>
    /// Converting a unit to itself is the common case and needs no library at all.
    /// </summary>
    /// <remarks>
    /// Asserted rather than assumed because the short-circuit is what makes a set stated in one unit throughout
    /// — which is most of them — cost nothing, and because it must return the value *unchanged* rather than
    /// round-tripped through a parse.
    /// </remarks>
    [Fact]
    public void AUnitConvertsToItselfExactly()
    {
        Assert.True(UcumUnits.TryConvert(37.5m, "Cel", "Cel", out decimal converted));
        Assert.Equal(37.5m, converted);
    }

    [Theory]
    [InlineData("mL", "kg")]        // different dimensions
    [InlineData("nonsense$$", "L")] // does not parse
    [InlineData("mL", "")]          // no target
    public void AnImpossibleConversionIsRefusedRatherThanGuessed(string from, string to)
        => Assert.False(UcumUnits.TryConvert(1m, from, to, out _));

    /// <summary>
    /// The logarithmic units are refused, and every one this corpus contains is named.
    /// </summary>
    /// <remarks>
    /// Named individually rather than derived, so that a future RTMMS import — or a library release that starts
    /// supporting one — shows up as a failing test rather than as a silently different report. These five are
    /// the ones that must *stay* refused however capable the engine becomes: a mean of two decibel readings
    /// taken linearly is not a decibel, and pooling a pH arithmetically is meaningless. The two temperatures
    /// UCUM also defines by a function are converted, because their function is affine rather than logarithmic
    /// — see <see cref="TheTwoTemperaturesConvert"/>.
    /// </remarks>
    [Theory]
    [InlineData("[pH]")]
    [InlineData("dB")]
    [InlineData("dB[10.nV]")]
    [InlineData("dB[mW]")]
    [InlineData("dB[SPL]")]
    public void AUnitDefinedByALogarithmIsNotConverted(string special)
        => Assert.False(UcumUnits.TryCanonicalUnit(special, out _));

    /// <summary>
    /// The two temperatures convert, exactly, in both directions and against kelvin.
    /// </summary>
    /// <remarks>
    /// The magnitudes are stated as literals rather than computed, so that an arithmetic slip in the conversion
    /// cannot also write the expectation. `-40` is included because it is the one value the two scales agree
    /// on, so it passes under a converter that has lost its offset entirely — the neighbouring rows are what
    /// catch that, and it is here to catch the opposite mistake of applying an offset twice.
    /// </remarks>
    [Theory]
    [InlineData(37, "Cel", "[degF]", 98.6)]
    [InlineData(98.6, "[degF]", "Cel", 37)]
    [InlineData(100, "Cel", "[degF]", 212)]
    [InlineData(32, "[degF]", "Cel", 0)]
    [InlineData(-40, "Cel", "[degF]", -40)]
    [InlineData(0, "Cel", "K", 273.15)]
    [InlineData(273.15, "K", "Cel", 0)]
    [InlineData(32, "[degF]", "K", 273.15)]
    public void TheTwoTemperaturesConvert(decimal value, string from, string to, decimal expected)
    {
        Assert.True(UcumUnits.TryConvert(value, from, to, out decimal converted));
        Assert.Equal(expected, converted);
    }

    /// <summary>
    /// A temperature reduces to kelvin, which is what lets two scales of it be recognised as one group.
    /// </summary>
    /// <remarks>
    /// Grouping happens before converting — <see cref="UcumUnits.TryCanonicalUnit"/> decides *whether* two
    /// observations belong on one scale — so a Celsius reading beside a Fahrenheit one is only ever folded
    /// together because both answer kelvin here. Asserted against the engine's own reduction of <c>K</c> rather
    /// than against the literal, so the two cannot drift apart.
    /// </remarks>
    [Fact]
    public void ATemperatureReducesToKelvin()
    {
        Assert.True(UcumUnits.TryCanonicalUnit("K", out string? kelvin));
        Assert.True(UcumUnits.TryCanonicalUnit("Cel", out string? celsius));
        Assert.True(UcumUnits.TryCanonicalUnit("[degF]", out string? fahrenheit));

        Assert.Equal(kelvin, celsius);
        Assert.Equal(kelvin, fahrenheit);
    }

    /// <summary>
    /// Admitting the temperatures does not admit converting one to something that is not a temperature.
    /// </summary>
    /// <remarks>
    /// The special case is entered only when *both* units are temperatures, so a mutant widening it to either
    /// one would start answering for a pair the engine rightly refuses. That is the failure this pins.
    /// </remarks>
    [Theory]
    [InlineData("Cel", "mL")]
    [InlineData("mL", "Cel")]
    [InlineData("[degF]", "kg")]
    [InlineData("K", "dB")]
    public void ATemperatureDoesNotConvertToAnotherDimension(string from, string to)
        => Assert.False(UcumUnits.TryConvert(1m, from, to, out _));

    [Fact]
    public void CommensurableUnitsShareACanonicalUnit()
    {
        Assert.True(UcumUnits.TryCanonicalUnit("mL", out string? millilitres));
        Assert.True(UcumUnits.TryCanonicalUnit("L", out string? litres));

        Assert.Equal(millilitres, litres);
    }

    [Fact]
    public void UnitsOfDifferentDimensionsDoNot()
    {
        Assert.True(UcumUnits.TryCanonicalUnit("mL", out string? volume));
        Assert.True(UcumUnits.TryCanonicalUnit("kg", out string? mass));

        Assert.NotEqual(volume, mass);
    }

    /// <summary>
    /// A published spelling that the engine can work with is chosen from the set, not assumed to be the first.
    /// </summary>
    /// <remarks>
    /// `MDC_DIM_BEAT_PER_MIN` is the case that matters: the nomenclature spells it four ways and they are not
    /// interchangeable to the parser, so a caller taking any one of them would work or fail by luck.
    /// </remarks>
    [Fact]
    public void AUsableSpellingIsChosenFromThoseTheNomenclaturePublishes()
    {
        MdcTerm beatsPerMinute = MdcTerminology.Find(264864)!;

        string? chosen = UcumUnits.UsableSpelling(beatsPerMinute.Ucum);

        Assert.NotNull(chosen);
        Assert.Contains(chosen, beatsPerMinute.Ucum!);
        Assert.True(UcumUnits.TryCanonicalUnit(chosen, out _));
    }

    [Fact]
    public void AUnitWithNoUsableSpellingSaysSo()
        => Assert.Null(UcumUnits.UsableSpelling(MdcTerminology.Find(263136)!.Ucum)); // MDC_DIM_PH -> [pH]

    /// <summary>
    /// The nomenclature's two temperature units now have a usable spelling, where before they had none.
    /// </summary>
    /// <remarks>
    /// This is what the analysis surface actually reads: a unit with no usable spelling is labelled by its
    /// reference id and merges with nothing, so before the temperatures reduced, a trace mixing the two scales
    /// reported <c>MDC_DIM_DEGC</c> and <c>MDC_DIM_FAHR</c> as two groups that could never be reconciled.
    /// Pinned on the imported data rather than on the string, because it is the pairing of nomenclature unit to
    /// engine-usable spelling that carries the behaviour.
    /// </remarks>
    [Theory]
    [InlineData(268192, "Cel")]     // MDC_DIM_DEGC
    [InlineData(266560, "[degF]")]  // MDC_DIM_FAHR
    public void TheNomenclaturesTemperatureUnitsHaveAUsableSpelling(int code, string expected)
        => Assert.Equal(expected, UcumUnits.UsableSpelling(MdcTerminology.Find(code)!.Ucum));

    [Fact]
    public void NoSpellingAtAllIsNotAUsableOne()
        => Assert.Null(UcumUnits.UsableSpelling(null));

    /// <summary>
    /// How much of the nomenclature this can actually convert, pinned rather than described.
    /// </summary>
    /// <remarks>
    /// `design.md` states this reach as a figure, and a figure in prose goes stale silently: nothing re-measures
    /// it, because nothing has to. Stated here as literals so the document has something that fails. The gap
    /// between the two numbers is the units whose every published spelling the engine declines —
    /// the five logarithmic ones among them, which is the population the temperature exception was carved out of.
    /// </remarks>
    [Fact]
    public void TheReachOverTheNomenclaturesSpelledUnitsIsPinned()
    {
        IReadOnlyList<MdcTerm> spelled = [.. MdcTerminology.All.Where(t => t.Ucum is { Count: > 0 })];

        Assert.Equal(443, spelled.Count);
        Assert.Equal(437, spelled.Count(t => UcumUnits.UsableSpelling(t.Ucum) is not null));
    }

    /// <summary>
    /// The apostrophe in a UCUM code survives the import.
    /// </summary>
    /// <remarks>
    /// RTMMS writes it as the numeric character reference <c>&amp;#39;</c>, which the cell reader decoded only as
    /// one of five named entities — so <c>[arb'U]</c> reached the term set as <c>[arb&amp;#39;U]</c> in 112 of the
    /// 443 units carrying a spelling. That is not a cosmetic defect: it is a value no conformant message can
    /// match, so `MDC-UcumUnitMismatch` reported a disagreement for every message that spelled it correctly.
    /// Pinned here, on the data, because the reader's own test cannot see what the workbook actually contains.
    /// </remarks>
    [Fact]
    public void AUcumCodeContainingAnApostropheIsStoredDecoded()
    {
        Assert.Contains("[arb'U]", MdcTerminology.Find(271200)!.Ucum!);
        Assert.DoesNotContain(MdcTerminology.All, t => t.Ucum is not null && t.Ucum.Any(u => u.Contains("&#", StringComparison.Ordinal)));
    }

    #endregion
}
