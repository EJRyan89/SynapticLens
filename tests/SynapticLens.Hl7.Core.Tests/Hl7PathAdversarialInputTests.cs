using System.Globalization;
using CsCheck;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// A path is typed by a person, into the Simulator's substitutions and the Generator's fields, so every string is
/// a path someone will eventually type: it parses or is refused, and a parsed path reads or writes any message
/// without throwing.
/// </summary>
public class Hl7PathAdversarialInputTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    private static Gen<string> Index
        => Gen.Frequency(
            (4, Gen.Int[1, 4].Select(i => i.ToString(CultureInfo.InvariantCulture))),
            (1, Gen.OneOf("0", "-1", "2147483647", "2147483648", "99999999999999999999", "", " 1", "1.5", "x", "٣")));

    /// <summary>
    /// Paths with the grammar's shape, over segment ids that exist and do not, and indexes that are legal, zero,
    /// negative or past <see cref="int.MaxValue"/>.
    /// </summary>
    private static Gen<string> ShapedPath
        => Gen.Select(
            Gen.OneOf("MSH", "PID", "OBX", "OBR", "ZZZ", "msh", "PI", ""),
            Gen.Select(Gen.Bool, Index),
            Index,
            Gen.Select(Gen.Bool, Index),
            Gen.Int[0, 2],
            Index,
            Index,
            (seg, occ, position, rep, depth, comp, sub) =>
                seg + (occ.Item1 ? $"[{occ.Item2}]" : string.Empty) + "." + position
                + (rep.Item1 ? $"[{rep.Item2}]" : string.Empty)
                + (depth > 0 ? "." + comp : string.Empty) + (depth > 1 ? "." + sub : string.Empty));

    private static Gen<string> AnyPath
        => Gen.Frequency(
            (3, ShapedPath),
            (1, Gen.String[Gen.Char["MSHPIDOBX0123456789[].-~ "], 0, 30]),
            (1, Hl7Gen.AnyText));

    private static string Visible(string text)
        => text.Replace("\r", "<CR>", StringComparison.Ordinal);

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void AnyStringEitherParsesAsAPathOrIsRefused()
        => Fuzz.Check(AnyPath, path => _ = Hl7Path.TryParse(path, out _), Visible);

    [Fact]
    public void AParsedPathReadsAnyMessage()
        => Fuzz.Check(
            Gen.Select(AnyPath, Hl7Gen.Mutated),
            input =>
            {
                (string path, string text) = input;
                if (Hl7Path.TryParse(path, out Hl7PathRef r))
                {
                    Hl7Path.Get(new Hl7Parser().Parse(text), r);
                }
            },
            input => $"{Visible(input.Item1)} over {Visible(input.Item2)}");

    [Fact]
    public void ASubstitutionAppliesToAnyMessageOrIsReported()
        => Fuzz.Check(
            Gen.Select(AnyPath, Gen.OneOf("X", "", "a^b~c&d", "\\F\\", "|", "\r"), Hl7Gen.Mutated),
            input =>
            {
                (string path, string value, string text) = input;
                new FieldSubstitutor().Apply([new Hl7Parser().Parse(text)], [new FieldSubstitution(path, value)]);
            },
            input => $"{Visible(input.Item1)} := {Visible(input.Item2)} over {Visible(input.Item3)}");

    [Theory] // an index past three digits is refused at every level — the writer would otherwise build it
    [InlineData("PID.1000")]
    [InlineData("PID.2147483647")]
    [InlineData("PID.3[1000]")]
    [InlineData("OBX[1000].5")]
    [InlineData("PID.5.1000")]
    [InlineData("PID.5.1.1000")]
    public void AnIndexPastNineHundredNinetyNineIsRefused(string path)
        => Assert.False(Hl7Path.TryParse(path, out _));

    [Theory] // ...and 999 itself is an index like any other
    [InlineData("PID.999")]
    [InlineData("PID[999].999[999].999.999")]
    public void AnIndexOfNineHundredNinetyNineParses(string path)
        => Assert.True(Hl7Path.TryParse(path, out _));

    [Fact]
    public void AnOutOfRangeSubstitutionIsReportedRatherThanBuilt()
    {
        (IReadOnlyList<ParsedMessage> messages, IReadOnlyList<SubstitutionWarning> warnings) = new FieldSubstitutor()
            .Apply([new Hl7Parser().Parse("MSH|^~\\&|A\rPID|1\r")], [new FieldSubstitution("PID.2147483647", "X")]);

        Assert.Single(warnings);
        Assert.Equal("MSH|^~\\&|A\rPID|1\r", new Hl7Encoder().Encode(Assert.Single(messages)));
    }

    #endregion
}
