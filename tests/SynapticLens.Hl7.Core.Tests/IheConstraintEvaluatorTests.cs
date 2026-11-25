using System.Text.RegularExpressions;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// The assertion grammar the conformance profiles are written in. These pin the evaluator's semantics directly,
/// because two of them — existential versus universal quantification, and what an unvalued path means — are
/// invertible without any embedded profile noticing. Which rules fire on a real message is a conformance
/// guarantee and lives in <c>SynapticLens.Conformance.Tests.ValidationConformanceTests</c>.
/// </summary>
public partial class IheConstraintEvaluatorTests
{
    #region Non-Public Data Members

    private static readonly EncodingChars Standard = new('|', '^', '~', '\\', '&');

    // Index N is field N, as the parser lays a segment out. MSH-2 carries the encoding characters themselves.
    private static readonly string[] Msh =
    [
        "MSH", "|", "^~\\&", "App", "Fac", "R", "RF", "20240101120000", "", "ORU^R01^ORU_R01",
    ];

    #endregion

    #region Non-Public Properties/Methods

    // The shape MSH-7 must have: exactly fourteen digits.
    [GeneratedRegex(@"^\d{14}$")]
    private static partial Regex FourteenDigits();

    private static IheAssertion Value(
        IheAssertionKind kind,
        string path,
        string[] values,
        bool ignoreCase = false,
        bool atLeastOnce = false,
        bool passWhenNotPresent = true)
        => new(
            kind,
            path,
            values.ToHashSet(ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal),
            null,
            ignoreCase,
            atLeastOnce,
            passWhenNotPresent,
            []);

    private static IheAssertion Combinator(IheAssertionKind kind, params IheAssertion[] operands)
        => new(kind, null, null, null, false, false, true, operands);

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Theory]
    [InlineData("ORU^R01^ORU_R01", true)]
    [InlineData("ADT^A01^ADT_A01", false)]
    public void APlainTextTestComparesTheValueAtItsPath(string expected, bool holds)
        => Assert.Equal(
            holds,
            IheConstraintEvaluator.HoldsForSegment(
                Value(IheAssertionKind.PlainText, "9[1]", [expected]), Hl7Segments.Msh, Msh, Standard));

    [Fact]
    public void CaseSensitivityFollowsWhatTheProfileMarks()
    {
        Assert.False(IheConstraintEvaluator.HoldsForSegment(
            Value(IheAssertionKind.PlainText, "3[1]", ["app"]), Hl7Segments.Msh, Msh, Standard));

        Assert.True(IheConstraintEvaluator.HoldsForSegment(
            Value(IheAssertionKind.PlainText, "3[1]", ["app"], ignoreCase: true), Hl7Segments.Msh, Msh, Standard));
    }

    [Theory]
    [InlineData("EUI-64", true)]
    [InlineData("ISO", true)]
    [InlineData("DNS", false)]
    public void AStringListTestAdmitsAnyMemberOfItsListAndNothingElse(string idType, bool holds)
    {
        string[] fields = [.. Msh];
        fields[5] = idType;

        Assert.Equal(
            holds,
            IheConstraintEvaluator.HoldsForSegment(
                Value(IheAssertionKind.StringList, "5[1]", ["EUI-64", "ISO", "URN", "L"]),
                Hl7Segments.Msh,
                fields,
                Standard));
    }

    [Fact]
    public void AFormatTestMatchesThePatternAgainstTheValue()
    {
        IheAssertion digitsOnly = new(
            IheAssertionKind.Format, "7[1]", null, FourteenDigits(), false, false, true, []);

        Assert.True(IheConstraintEvaluator.HoldsForSegment(digitsOnly, Hl7Segments.Msh, Msh, Standard));

        string[] malformed = [.. Msh];
        malformed[7] = "2024-01-01";
        Assert.False(IheConstraintEvaluator.HoldsForSegment(digitsOnly, Hl7Segments.Msh, malformed, Standard));
    }

    [Fact]
    public void CombinatorsHoldExactlyWhenTheirOperandsSay()
    {
        IheAssertion right = Value(IheAssertionKind.PlainText, "3[1]", ["App"]);
        IheAssertion wrong = Value(IheAssertionKind.PlainText, "3[1]", ["Other"]);

        Assert.True(IheConstraintEvaluator.HoldsForSegment(Combinator(IheAssertionKind.And, right, right), Hl7Segments.Msh, Msh, Standard));
        Assert.False(IheConstraintEvaluator.HoldsForSegment(Combinator(IheAssertionKind.And, right, wrong), Hl7Segments.Msh, Msh, Standard));
        Assert.True(IheConstraintEvaluator.HoldsForSegment(Combinator(IheAssertionKind.Or, wrong, right), Hl7Segments.Msh, Msh, Standard));
        Assert.False(IheConstraintEvaluator.HoldsForSegment(Combinator(IheAssertionKind.Or, wrong, wrong), Hl7Segments.Msh, Msh, Standard));
        Assert.True(IheConstraintEvaluator.HoldsForSegment(Combinator(IheAssertionKind.Not, wrong), Hl7Segments.Msh, Msh, Standard));
        Assert.False(IheConstraintEvaluator.HoldsForSegment(Combinator(IheAssertionKind.Not, right), Hl7Segments.Msh, Msh, Standard));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void AnUnvaluedPathIsJudgedByTheBehaviourTheProfileStates(bool passWhenNotPresent, bool holds)
        // MSH-8 is empty in the fixture. This is the distinction that decides whether a constraint on a field's
        // contents also reports the field's absence — which is the usage rules' claim, not a constraint's.
        => Assert.Equal(
            holds,
            IheConstraintEvaluator.HoldsForSegment(
                Value(IheAssertionKind.PlainText, "8[1]", ["anything"], passWhenNotPresent: passWhenNotPresent),
                Hl7Segments.Msh,
                Msh,
                Standard));

    [Fact]
    public void AnAtLeastOnceTestIsSatisfiedByOneRepetitionWhileTheDefaultDemandsThemAll()
    {
        string[] fields = [.. Msh];
        fields[3] = "Wrong~App"; // two repetitions, only the second matching

        IheAssertion existential = Value(IheAssertionKind.PlainText, "3[*]", ["App"], atLeastOnce: true);
        IheAssertion universal = Value(IheAssertionKind.PlainText, "3[*]", ["App"]);

        Assert.True(IheConstraintEvaluator.HoldsForSegment(existential, Hl7Segments.Msh, fields, Standard));
        Assert.False(IheConstraintEvaluator.HoldsForSegment(universal, Hl7Segments.Msh, fields, Standard));
    }

    [Fact]
    public void APathReachesTheComponentAndSubcomponentItNames()
    {
        string[] fields = [.. Msh];
        fields[4] = "Fac^Sub&Deeper";

        Assert.Equal(["R01"], IheConstraintEvaluator.SelectInSegment("9[1].2[1]", Hl7Segments.Msh, fields, Standard));
        Assert.Equal(["Sub&Deeper"], IheConstraintEvaluator.SelectInSegment("4[1].2[1]", Hl7Segments.Msh, fields, Standard));
        Assert.Equal(["Deeper"], IheConstraintEvaluator.SelectInSegment("4[1].2[1].2[1]", Hl7Segments.Msh, fields, Standard));
    }

    [Fact]
    public void APathRootedAtOneValueNamesThatValueOrItsComponents()
    {
        Assert.Equal(["A^B^C"], IheConstraintEvaluator.SelectInValue(".", "A^B^C", Standard));
        Assert.Equal(["C"], IheConstraintEvaluator.SelectInValue("3[1]", "A^B^C", Standard));
        Assert.Empty(IheConstraintEvaluator.SelectInValue("9[1]", "A^B^C", Standard));
    }

    [Fact]
    public void TheSeparatorBearingFieldsAreTakenAsWritten()
    {
        // MSH-2 declares the repetition and component characters, so splitting it by them would leave '^' where
        // '^~\&' was and make the profile's own constraint on it unsatisfiable by any conformant message.
        Assert.Equal(["^~\\&"], IheConstraintEvaluator.SelectInSegment("2[1]", Hl7Segments.Msh, Msh, Standard));

        Assert.True(IheConstraintEvaluator.HoldsForSegment(
            Value(IheAssertionKind.PlainText, "2[1]", ["^~\\&"]), Hl7Segments.Msh, Msh, Standard));
    }

    [Fact]
    public void APositionBeyondTheSegmentSelectsNothing()
        => Assert.Empty(IheConstraintEvaluator.SelectInSegment("99[1]", Hl7Segments.Msh, Msh, Standard));

    [Fact]
    public void TheFieldPositionOfAnAssertionIsTheOneItsFirstLeafNames()
    {
        Assert.Equal(21, IheConstraintEvaluator.FieldPosition(
            Combinator(
                IheAssertionKind.And,
                Combinator(IheAssertionKind.Or, Value(IheAssertionKind.PlainText, "21[*].3[1]", ["x"])),
                Value(IheAssertionKind.PlainText, "15[1]", ["AL"]))));

        Assert.Null(IheConstraintEvaluator.FieldPosition(Value(IheAssertionKind.Format, ".", [])));
    }

    #endregion
}
