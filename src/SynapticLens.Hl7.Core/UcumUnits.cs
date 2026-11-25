using Fhir.Metrics;

namespace SynapticLens.Hl7.Core;

/// <summary>
/// Converts values between UCUM units, and says when it cannot.
/// </summary>
/// <remarks>
/// A thin seam over <c>Fhir.Metrics</c> (BSD-3-Clause, no dependencies of its own), which does the actual
/// expression parsing: <c>dyn.s.cm-5.m2</c> reduces to a dimension and a factor, and that is not a string
/// comparison. It is that library because it parses UCUM itself: <c>UnitsNet</c> and <c>CaliperSharp</c> model
/// units in type systems of their own, so a nomenclature unit's published spelling is not an input either accepts.
/// <para>
/// **Every member answers <see langword="false"/> rather than throwing**, and that is the library's own
/// behaviour rather than a wrapper's caution: it returns false for an unparseable expression, for units of
/// different dimensions, and for the units UCUM defines by a *function* rather than a factor. Refusing that
/// last group is correct for most of it: decibels and pH are logarithmic, so pooling them arithmetically is
/// meaningless whatever a converter says.
/// </para>
/// <para>
/// **The two temperatures are the exception, and they are converted here.** <c>Cel</c> and <c>[degF]</c> are
/// defined by a function like the rest, but that function is *affine* rather than logarithmic — so a minimum, a
/// maximum and a mean all survive it, and a reader mixing the two scales expects one group rather than two. No
/// library does it for us: <c>Fhir.Metrics</c> declines both, and no other UCUM package is adopted widely enough
/// to decide clinical magnitudes. The list below is therefore of the units this converts *despite* the library,
/// not of the units the library refuses.
/// </para>
/// <para>
/// **There is deliberately no list of which units are special.** The library's answer is authoritative and
/// covers more than a hand-kept list would; a constant naming the seven this corpus happens to contain would be
/// a second source of truth that a future import could silently outgrow. What is pinned instead is the
/// *behaviour*, in tests that name the five still refused.
/// </para>
/// </remarks>
public static class UcumUnits
{
    #region Non-Public Data Members

    // UCUM's identifier as the library expects it alongside a unit. Constant rather than a parameter: this
    // application has one unit system, and threading it through every call would offer a choice that does not
    // exist.
    private const string UcumSystem = "http://unitsofmeasure.org";

    // The service reads and indexes UCUM's essence on construction, so it is built once. Lazy for the reason
    // the term set is: most messages never reach a conversion.
    private static readonly Lazy<IMetricService> Service = new(static () => new FhirMetricService());

    // The three scales of one quantity, and the only units this converts that the library will not. Kelvin is
    // here as the scale the other two are stated against rather than because the nomenclature uses it — it
    // publishes Cel and [degF] and no kelvin unit — so that the pivot below is a real UCUM unit a caller may
    // also name, instead of an internal convention.
    private const string Kelvin = "K";
    private const string Celsius = "Cel";
    private const string Fahrenheit = "[degF]";

    #endregion

    #region Non-Public Methods

    /// <summary>
    /// Whether this expression is one of the three temperature scales the affine special case covers.
    /// </summary>
    /// <remarks>
    /// Ordinal and exact: UCUM is case-sensitive, and <c>cel</c> is not <c>Cel</c>. A prefixed kelvin such as
    /// <c>mK</c> is deliberately *not* matched — the library converts it perfectly well, and matching it here
    /// would take a working conversion away from the engine to reimplement it.
    /// </remarks>
    private static bool IsTemperature(string ucum)
        => string.Equals(ucum, Kelvin, StringComparison.Ordinal)
            || string.Equals(ucum, Celsius, StringComparison.Ordinal)
            || string.Equals(ucum, Fahrenheit, StringComparison.Ordinal);

    /// <summary>
    /// One temperature converted through Celsius, which is the pivot that keeps the arithmetic exact.
    /// </summary>
    /// <remarks>
    /// **Multiplied before divided, every time.** `decimal` is base-10 and exact for the constants involved, so
    /// <c>37 * 9 / 5 + 32</c> is exactly <c>98.6</c> where <c>37 * (9m / 5m)</c> need not be. The same ordering
    /// is why the inverse subtracts before scaling. Both directions are stated rather than derived from one, so
    /// a slip in either shows up as a failing row rather than as a self-consistent round trip.
    /// </remarks>
    private static decimal ThroughCelsius(decimal value, string from, string to)
    {
        decimal celsius = from switch
        {
            Kelvin => value - 273.15m,
            Fahrenheit => ((value - 32m) * 5m) / 9m,
            _ => value,
        };

        return to switch
        {
            Kelvin => celsius + 273.15m,
            Fahrenheit => ((celsius * 9m) / 5m) + 32m,
            _ => celsius,
        };
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// Converts <paramref name="value"/> from one UCUM unit to another.
    /// </summary>
    /// <param name="value">The magnitude, in <paramref name="from"/>.</param>
    /// <param name="from">The UCUM expression the value is stated in.</param>
    /// <param name="to">The UCUM expression to express it in.</param>
    /// <param name="converted">The converted magnitude, or zero when this returns false.</param>
    /// <returns>
    /// Whether the conversion could be made. False for an expression that does not parse, for units of
    /// different dimensions, and for a unit UCUM defines by a function.
    /// </returns>
    public static bool TryConvert(decimal value, string from, string to, out decimal converted)
    {
        converted = 0m;
        if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to))
        {
            return false;
        }

        // Identity short-circuits the library entirely, which matters because the common case in a message set
        // is one unit throughout: the units are equal, so there is nothing to parse and nothing that can fail.
        if (string.Equals(from, to, StringComparison.Ordinal))
        {
            converted = value;
            return true;
        }

        // **Both, not either.** A temperature paired with anything else is a conversion the library is right to
        // refuse, so the special case is entered only when both ends are temperatures and every other pair —
        // including `K` to `mK`, which the engine handles — falls through untouched.
        if (IsTemperature(from) && IsTemperature(to))
        {
            converted = ThroughCelsius(value, from, to);
            return true;
        }

        if (!Service.Value.TryConvertTo((value, from, UcumSystem), to, out (decimal Value, string Unit, string? System)? result))
        {
            return false;
        }

        // No null check: the library annotates the result non-null when it answers true, and testing it anyway
        // is an expression the analyzer can prove never fires. Reading it directly means a library that broke
        // that promise would throw here rather than return a quietly wrong zero.
        converted = result.Value.Value;
        return true;
    }

    /// <summary>
    /// The unit two values must share before they can be compared — UCUM's canonical form.
    /// </summary>
    /// <remarks>
    /// Decides *whether* two observations belong on one scale before converting either. Two spellings of
    /// one unit reduce to the same canonical unit; two units of different dimensions do not.
    /// <para>
    /// **This is not a substitute for <see cref="TryConvert"/> agreeing.** The library reduces <c>{beat}/min</c>
    /// to <c>1.s-1</c> and <c>/min</c> to <c>s-1</c> and will not convert between them, so equal canonical units
    /// are necessary rather than sufficient. Group on this, then convert, and honour a refusal.
    /// </para>
    /// </remarks>
    /// <param name="ucum">The UCUM expression to reduce.</param>
    /// <param name="canonical">The canonical unit, or null when this returns false.</param>
    /// <returns>Whether the expression reduces at all.</returns>
    public static bool TryCanonicalUnit(string ucum, out string? canonical)
    {
        canonical = null;
        if (string.IsNullOrWhiteSpace(ucum))
        {
            return false;
        }

        // A temperature reduces to whatever the engine reduces kelvin to, which is what puts Celsius and
        // Fahrenheit readings in one group before either is converted. Asked of the engine rather than written
        // as a literal, so the canonical spelling has one source however the library states it.
        if (IsTemperature(ucum))
        {
            ucum = Kelvin;
        }

        if (!Service.Value.TryCanonicalize((1m, ucum, UcumSystem), out (decimal Value, string Unit, string? System)? result))
        {
            return false;
        }

        canonical = result.Value.Unit;
        return true;
    }

    /// <summary>
    /// The first of a unit's published spellings this library can actually work with, or null if none.
    /// </summary>
    /// <remarks>
    /// The nomenclature publishes a *set* per unit, and they are not equally usable: a beat per minute is
    /// <c>{beat}/min</c>, <c>{beats}/min</c>, <c>1/min</c> and <c>/min</c>. Picking one that reduces is what lets
    /// most of the nomenclature's spelled units convert at all, where insisting on any single spelling would
    /// lose the ones whose first entry the library declines. Ordinal-sorted before choosing, so the answer does
    /// not depend on set iteration order and a re-import cannot quietly change which spelling a report is
    /// stated in. **How many units that reaches is a measurement, so it is pinned in a test rather than written
    /// here** — see <c>UcumUnitsTests.TheReachOverTheNomenclaturesSpelledUnitsIsPinned</c>, with the figure in
    /// <c>docs/reference/design.md</c>.
    /// </remarks>
    /// <param name="spellings">The unit's published UCUM spellings, from <see cref="MdcTerm.Ucum"/>.</param>
    /// <returns>A usable spelling, or null when none of them reduces.</returns>
    public static string? UsableSpelling(IReadOnlySet<string>? spellings)
        => spellings?.Order(StringComparer.Ordinal).FirstOrDefault(s => TryCanonicalUnit(s, out _));

    #endregion
}
