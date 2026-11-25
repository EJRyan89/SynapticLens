using CsCheck;

namespace SynapticLens.TestSupport;

/// <summary>
/// Runs a property over generated inputs: a fixed, reproducible set in the gate, and an open-ended random search
/// when someone asks for one.
/// </summary>
/// <remarks>
/// <b>The gate replays the same cases on every run.</b> Case <c>i</c> is drawn from a generator seeded with
/// stream <c>i</c> of one pinned seed, so the inputs depend only on the generator's code. A property therefore
/// fails in the change that breaks it and not in an unrelated one that happens to draw an unlucky case — a random
/// gate finds more over time, and charges each finding to whoever was pushing at the moment. CsCheck's own
/// <c>Sample</c> is not used here because a seed passed to it fixes only the first iteration.
/// <para>
/// <b>Exploring</b> is the other half, and it is a local act: set <c>SYNAPTICLENS_FUZZ=explore</c> and each
/// property runs CsCheck's random search for <see cref="ExploreSeconds"/>, shrinking whatever it finds. A
/// counterexample becomes a named test beside the property, so the gate learns it permanently. A gate failure
/// prints the failing case's seed; <c>SYNAPTICLENS_FUZZ_SEED=&lt;seed&gt;</c> replays that one case through
/// <c>Sample</c>, which shrinks it.
/// </para>
/// <para>
/// This runs a property the suite supplies and reports which input broke it; it asserts nothing of its own, which
/// is what keeps it within what the support project may hold.
/// </para>
/// </remarks>
public static class Fuzz
{
    #region Non-Public Data Members

    // Any fixed value would do; what matters is that it never changes between runs.
    private const ulong PinnedSeed = 0x5EED_AD7E_1257_1A15;

    private const string ModeVariable = "SYNAPTICLENS_FUZZ";
    private const string SeedVariable = "SYNAPTICLENS_FUZZ_SEED";
    private const string ExploreMode = "explore";

    #endregion

    #region Non-Public Properties/Methods

    private static bool Exploring
        => string.Equals(Environment.GetEnvironmentVariable(ModeVariable), ExploreMode, StringComparison.Ordinal);

    private static string? NullIfEmpty(string? value)
        => string.IsNullOrEmpty(value) ? null : value;

    /// <summary>
    /// The gate's inputs: case <c>i</c> drawn from stream <c>i</c> of the pinned seed, with the seed string that
    /// replays it.
    /// </summary>
    private static IEnumerable<(uint Index, string Seed, T Value)> GateInputs<T>(Gen<T> gen, int cases)
    {
        for (uint i = 0; i < cases; i++)
        {
            PCG pcg = new(i, PinnedSeed);
            string seed = pcg.ToString();
            yield return (i, seed, gen.Generate(pcg, null, out _));
        }
    }

    private static FuzzCounterexampleException Counterexample<T>(
        uint index, string seed, T value, Func<T, string>? print, Exception failure)
        => new($"Case {index} failed (replay with {SeedVariable}={seed}): {Describe(value, print)}", failure);

    private static string Describe<T>(T value, Func<T, string>? print)
    {
        string text = print is not null ? print(value) : value?.ToString() ?? "null";
        const int Limit = 2_000;
        return text.Length <= Limit ? text : $"{text[..Limit]}… ({text.Length} chars)";
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// How many cases the gate draws per property unless the caller names a number.
    /// </summary>
    public const int GateCases = 400;

    /// <summary>
    /// How long an exploring run searches each property.
    /// </summary>
    public const int ExploreSeconds = 60;

    /// <summary>
    /// Runs <paramref name="property"/> over inputs from <paramref name="gen"/>; the property signals failure by
    /// throwing.
    /// </summary>
    /// <param name="gen">The input generator.</param>
    /// <param name="property">What must hold for every input.</param>
    /// <param name="print">Renders an input for the failure message; <c>ToString</c> when omitted.</param>
    /// <param name="cases">How many cases the gate draws.</param>
    public static void Check<T>(Gen<T> gen, Action<T> property, Func<T, string>? print = null, int cases = GateCases)
    {
        string? replay = Environment.GetEnvironmentVariable(SeedVariable);
        if (!string.IsNullOrEmpty(replay) || Exploring)
        {
            gen.Sample(property, seed: NullIfEmpty(replay), iter: long.MaxValue, time: ExploreSeconds, print: print);
            return;
        }

        foreach ((uint i, string seed, T value) in GateInputs(gen, cases))
        {
            try
            {
                property(value);
            }
            catch (Exception ex)
            {
                throw Counterexample(i, seed, value, print, ex);
            }
        }
    }

    /// <summary>
    /// <see cref="Check{T}"/> for a property that has to await something — a receiver answering over a channel.
    /// </summary>
    /// <param name="gen">The input generator.</param>
    /// <param name="property">What must hold for every input.</param>
    /// <param name="print">Renders an input for the failure message; <c>ToString</c> when omitted.</param>
    /// <param name="cases">How many cases the gate draws.</param>
    public static async Task CheckAsync<T>(
        Gen<T> gen, Func<T, Task> property, Func<T, string>? print = null, int cases = GateCases)
    {
        string? replay = Environment.GetEnvironmentVariable(SeedVariable);
        if (!string.IsNullOrEmpty(replay) || Exploring)
        {
            await gen.SampleAsync(
                    property, seed: NullIfEmpty(replay), iter: long.MaxValue, time: ExploreSeconds, print: print)
                .ConfigureAwait(false);
            return;
        }

        foreach ((uint i, string seed, T value) in GateInputs(gen, cases))
        {
            try
            {
                await property(value).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                throw Counterexample(i, seed, value, print, ex);
            }
        }
    }

    #endregion
}
