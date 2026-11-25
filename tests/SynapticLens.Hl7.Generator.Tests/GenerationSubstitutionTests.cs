using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Generator.Tests;

/// <summary>
/// Generated fields are the generator's escape hatch: whatever the template does not expose, a path reaches.
/// </summary>
/// <remarks>
/// Kept apart from <see cref="Hl7MessageGeneratorTests"/>, which pins the generator-validator relationship.
/// These pin the opposite property — that a caller may deliberately depart from it, may vary a field across the
/// set, and is told when either could not be done.
/// </remarks>
public class GenerationSubstitutionTests
{
    #region Non-Public Data Members

    private readonly Hl7MessageGenerator _generator = new();

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// One value on every message.
    /// </summary>
    private static GeneratedField Uniform(string path, string value)
        => new(path, FieldValueMode.Uniform, [value]);

    /// <summary>
    /// Values cycled across the set by message index.
    /// </summary>
    private static GeneratedField Cycle(string path, params string[] values)
        => new(path, FieldValueMode.Cycle, values);

    /// <summary>
    /// Generate <paramref name="count"/> messages of <paramref name="msgType"/> with <paramref name="fields"/>.
    /// </summary>
    private GenerationResult Generate(string msgType, int count, params GeneratedField[] fields)
        => _generator.Generate(new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = msgType, Count = count, Fields = fields });

    /// <summary>
    /// The value of one field in each generated message, in order.
    /// </summary>
    private static string[] ValuesOf(GenerationResult result, string segment, int field)
        => [.. result.Messages.Select(m => m.Field(segment, field))];

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// A field the typed spec has no property for is still reachable.
    /// </summary>
    /// <remarks>
    /// The whole point of the feature: OBX-5 is the observation value, and before this every generated message
    /// carried the same hard-coded 72.
    /// </remarks>
    [Fact]
    public void AFieldTheSpecDoesNotExposeIsStillReachable()
    {
        GenerationResult result = Generate(Hl7MessageTypes.OruR01, 1, Uniform("OBX.5", "99"));

        ParsedMessage msg = Assert.Single(result.Messages);
        Assert.Equal("99", msg.Field(Hl7Segments.Obx, 5));
        Assert.Empty(result.Warnings);
    }

    /// <summary>
    /// A path may address a component rather than the whole field.
    /// </summary>
    [Fact]
    public void APathReachesAComponent()
    {
        GenerationResult result = Generate(Hl7MessageTypes.AdtA01, 1, Uniform("PID.5.1", "Bloggs"));

        ParsedMessage msg = Assert.Single(result.Messages);
        Assert.StartsWith("Bloggs^", msg.Field(Hl7Segments.Pid, 5), StringComparison.Ordinal);
    }

    /// <summary>
    /// Addressing a repetition the generated message does not yet have adds it rather than replacing the first.
    /// </summary>
    /// <remarks>
    /// The generator emits one PID-3 repetition, so this exercises the growth path in
    /// <c>Hl7Path.ComputeFieldValue</c> — the code whose earlier version silently discarded later repetitions.
    /// </remarks>
    [Fact]
    public void APathReachesANamedRepetition()
    {
        GenerationResult result = Generate(Hl7MessageTypes.AdtA01, 1, Uniform("PID.3[2]", "SECOND"));

        ParsedMessage msg = Assert.Single(result.Messages);
        string pid3 = msg.Field(Hl7Segments.Pid, 3);
        Assert.EndsWith("~SECOND", pid3, StringComparison.Ordinal);
        Assert.StartsWith("MRN0001", pid3, StringComparison.Ordinal);
    }

    /// <summary>
    /// A uniform field reaches every message, not only the first.
    /// </summary>
    /// <remarks>
    /// The regression guarding the behaviour that shipped before the mode existed. Uniform must stay exactly
    /// what it was; the mode was added to make the *other* case sayable, not to change this one.
    /// </remarks>
    [Fact]
    public void AUniformFieldReachesEveryMessageInTheSet()
    {
        GenerationResult result = Generate(Hl7MessageTypes.OruR01, 3, Uniform("OBX.5", "42"));

        Assert.Equal(["42", "42", "42"], ValuesOf(result, Hl7Segments.Obx, 5));
        Assert.Empty(result.Warnings);
    }

    /// <summary>
    /// A cycled field takes its values in turn across the set.
    /// </summary>
    /// <remarks>
    /// The feature. A uniform set is one device to <c>DeviceTracker</c> however many messages it holds, so
    /// without this nothing downstream — device rollup, per-device timing, receiver grouping — has more than one
    /// bucket to work with.
    /// </remarks>
    [Fact]
    public void ACycledFieldTakesItsValuesInTurn()
    {
        GenerationResult result = Generate(Hl7MessageTypes.OruR01, 4, Cycle("OBX.5", "A", "B"));

        Assert.Equal(["A", "B", "A", "B"], ValuesOf(result, Hl7Segments.Obx, 5));
        Assert.Empty(result.Warnings);
    }

    /// <summary>
    /// A list that does not divide the message count wraps rather than running out.
    /// </summary>
    [Fact]
    public void ACycledListThatDoesNotDivideTheCountWraps()
    {
        GenerationResult result = Generate(Hl7MessageTypes.OruR01, 4, Cycle("OBX.5", "A", "B", "C"));

        Assert.Equal(["A", "B", "C", "A"], ValuesOf(result, Hl7Segments.Obx, 5));
    }

    /// <summary>
    /// A uniform field given several values uses the first and says so.
    /// </summary>
    /// <remarks>
    /// The mode exists so intent is stated rather than inferred from how many values were supplied — so the one
    /// combination that contradicts itself has to be reported. Silently dropping the extras would rebuild the
    /// ambiguity the mode was added to remove.
    /// </remarks>
    [Fact]
    public void AUniformFieldWithSeveralValuesUsesTheFirstAndWarns()
    {
        GenerationResult result = _generator.Generate(new GenerationSpec
        {
            Standard = Targets.ItiCommonV26,
            MsgType = Hl7MessageTypes.OruR01,
            Count = 2,
            Fields = [new GeneratedField("OBX.5", FieldValueMode.Uniform, ["A", "B"])],
        });

        Assert.Equal(["A", "A"], ValuesOf(result, Hl7Segments.Obx, 5));
        Assert.Contains(result.Warnings, w => w.Path == "OBX.5");
    }

    /// <summary>
    /// A field with no values at all is reported and changes nothing.
    /// </summary>
    [Fact]
    public void AFieldWithNoValuesIsReportedAndChangesNothing()
    {
        GenerationResult result = _generator.Generate(new GenerationSpec
        {
            Standard = Targets.ItiCommonV26,
            MsgType = Hl7MessageTypes.OruR01,
            Count = 2,
            Fields = [new GeneratedField("OBX.5", FieldValueMode.Cycle, [])],
        });

        Assert.Equal(["72", "72"], ValuesOf(result, Hl7Segments.Obx, 5));
        Assert.Contains(result.Warnings, w => w.Path == "OBX.5");
    }

    /// <summary>
    /// A field naming a segment the structure did not produce is reported, not silently dropped.
    /// </summary>
    /// <remarks>
    /// Adding a segment is deliberately out of scope, so this path has to say something: a field that does
    /// nothing and reports nothing is the silent-degradation trap in the review guidelines.
    /// </remarks>
    [Fact]
    public void AnAbsentSegmentIsReportedRatherThanSilentlySkipped()
    {
        GenerationResult result = Generate(Hl7MessageTypes.AdtA01, 1, Uniform("ZZZ.1", "x"));

        Assert.Single(result.Messages);
        Assert.Single(result.Warnings, w => w.Path == "ZZZ.1");
    }

    /// <summary>
    /// A cycled field naming an absent segment is reported too, once per message.
    /// </summary>
    [Fact]
    public void ACycledFieldOnAnAbsentSegmentIsAlsoReported()
    {
        GenerationResult result = Generate(Hl7MessageTypes.AdtA01, 2, Cycle("ZZZ.1", "x", "y"));

        Assert.Equal(2, result.Warnings.Count(w => w.Path == "ZZZ.1"));
    }

    /// <summary>
    /// A path that does not parse is reported for the same reason.
    /// </summary>
    [Fact]
    public void AnUnparseablePathIsReported()
    {
        GenerationResult result = Generate(Hl7MessageTypes.AdtA01, 1, Uniform("nonsense", "x"));

        Assert.Single(result.Warnings, w => w.Path == "nonsense");
    }

    /// <summary>
    /// A field value that breaks conformance is generated and reported, never refused.
    /// </summary>
    /// <remarks>
    /// The decision this feature was designed around, made executable. IHE raises MSH-3 to R+, so blanking it
    /// is a real violation — and the caller gets the message plus the verdict rather than a rejection, which is
    /// what makes deliberately-invalid test data possible.
    /// </remarks>
    [Fact]
    public void AFieldValueThatBreaksConformanceStillGeneratesAndTheVerdictSaysSo()
    {
        GenerationResult result = Generate(Hl7MessageTypes.AdtA01, 1, Uniform("MSH.3", string.Empty));

        ParsedMessage msg = Assert.Single(result.Messages);
        Assert.Equal(string.Empty, msg.Field(Hl7Segments.Msh, 3));
        Assert.Contains(
            new Hl7Validator(Hl7Standard.Default).Validate(msg),
            v => v.Severity == Severity.Error);
    }

    /// <summary>
    /// Overwriting MSH-10 collapses the per-message control ids the generator otherwise guarantees.
    /// </summary>
    /// <remarks>
    /// Pinned rather than prevented. §8.2 guarantees a unique control id per generated message, and a caller
    /// can now take that away — which matters because an ACK correlates on MSH-10, so duplicates make responses
    /// ambiguous. Stating it here keeps the guarantee's real boundary in the suite rather than in prose.
    /// </remarks>
    [Fact]
    public void OverwritingTheControlIdMakesItIdenticalAcrossTheSet()
    {
        GenerationResult result = Generate(Hl7MessageTypes.AdtA01, 3, Uniform("MSH.10", "SAME"));

        Assert.Equal(["SAME", "SAME", "SAME"], ValuesOf(result, Hl7Segments.Msh, 10));
    }

    /// <summary>
    /// Cycling MSH-10 is how a caller keeps control ids distinct while setting them.
    /// </summary>
    [Fact]
    public void CyclingTheControlIdKeepsTheMessagesDistinguishable()
    {
        GenerationResult result = Generate(Hl7MessageTypes.AdtA01, 3, Cycle("MSH.10", "ONE", "TWO", "THREE"));

        Assert.Equal(["ONE", "TWO", "THREE"], ValuesOf(result, Hl7Segments.Msh, 10));
    }

    /// <summary>
    /// A spec with no fields reports nothing and is unchanged.
    /// </summary>
    [Fact]
    public void NoFieldsMeansNoWarningsAndAnUntouchedSet()
    {
        GenerationResult result = Generate(Hl7MessageTypes.AdtA01, 1);

        Assert.Single(result.Messages);
        Assert.Empty(result.Warnings);
    }

    #endregion
}
