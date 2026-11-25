namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// The lexical form of the primitive types the validator judges, and — as much to the point — the ones it does
/// not.
/// </summary>
/// <remarks>
/// A unit suite: <em>that</em> a malformed number is reported under an applied profile is the conformance claim
/// and lives there, sourced to HL7 v2.6 Chapter 2A. What each grammar accepts at its edges is the engine's own
/// business, and the edges are where a rule of this kind does damage — an Error on a conformant value is worse
/// than no rule at all, so the leniency below is deliberate rather than incidental.
/// </remarks>
public class Hl7PrimitiveTypesTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Theory]
    [InlineData("5")]
    [InlineData("0")]
    [InlineData("+5")]
    [InlineData("-5")]
    [InlineData("5.5")]
    [InlineData("-0.001")]
    // Both half-written forms are accepted. HL7 states a sign, digits and at most one decimal point, and says
    // nothing that excludes either; a rule reporting an Error has to be sure, and neither of these is ambiguous
    // enough to call wrong.
    [InlineData("5.")]
    [InlineData(".5")]
    public void AWellFormedNumberIsNotReported(string value)
        => Assert.False(Hl7PrimitiveTypes.IsMalformed("NM", value));

    [Theory]
    [InlineData("abc")]
    [InlineData("5.5.5")]
    // Scientific notation is a number in most languages and is not one in HL7: the type is a sign, digits and a
    // decimal point, so an exponent has no reading here.
    [InlineData("1e3")]
    [InlineData("5 ")]
    [InlineData(" 5")]
    [InlineData("+")]
    [InlineData("-")]
    [InlineData(".")]
    [InlineData("5mL")]
    public void AMalformedNumberIsReported(string value)
        => Assert.True(Hl7PrimitiveTypes.IsMalformed("NM", value));

    [Theory]
    [InlineData("1")]
    [InlineData("0")]
    [InlineData("1234")]
    // A sequence id is a non-negative integer "in the form of an NM field", and a leading plus is that form. No
    // sender writes one, which is exactly why accepting it costs nothing and refusing it could cost a false Error.
    [InlineData("+1")]
    public void AWellFormedSequenceIdIsNotReported(string value)
        => Assert.False(Hl7PrimitiveTypes.IsMalformed("SI", value));

    [Theory]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("A")]
    [InlineData("1a")]
    public void AMalformedSequenceIdIsReported(string value)
        => Assert.True(Hl7PrimitiveTypes.IsMalformed("SI", value));

    /// <summary>
    /// The four-character maximum on a sequence id is a length claim, and <c>Field-Length</c> owns those.
    /// </summary>
    [Fact]
    public void AnOverlongSequenceIdIsNotThisRulesConcern()
        => Assert.False(Hl7PrimitiveTypes.IsMalformed("SI", "123456"));

    /// <summary>
    /// A type outside the allow-list is never judged, whatever it is handed.
    /// </summary>
    /// <remarks>
    /// The two placeholders matter most. A profile records <c>-</c> and <c>var</c> as definitions with no
    /// components, so anything deciding what to judge by shape rather than by name would take both for primitives
    /// — and <c>var</c> governs <c>OBX-5</c>, whose value is whatever the observation says it is.
    /// <para>
    /// <b>The date types are here for a different reason, and this is the guard against merging the two form
    /// checks.</b> This method's production caller is the profile rule, and every embedded profile states a
    /// <c>format</c> constraint on its own date definitions, already reported as
    /// <c>Profile-ConstraintViolated</c>. <c>Field-DataType</c> does judge dates, at base scope, through
    /// <see cref="Hl7PrimitiveTypes.IsMalformedTimestamp"/> — so anyone folding that back in here to save a
    /// method would make the profile rule report one malformed date twice. This case is what fails if they do.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("-")]
    [InlineData("var")]
    [InlineData("DTM")]
    [InlineData("DT")]
    [InlineData("TM")]
    [InlineData("ST")]
    [InlineData("ID")]
    [InlineData("IS")]
    [InlineData("GTS")]
    [InlineData("CWE")]
    [InlineData("")]
    public void AnUnjudgedTypeIsNeverReported(string baseType)
        => Assert.False(Hl7PrimitiveTypes.IsMalformed(baseType, "definitely not a number"));

    /// <summary>
    /// An absent value says nothing about its type, and HL7's explicit null is a statement that there is none.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\"\"")]
    public void AnAbsentOrExplicitlyNullValueIsNotReported(string? value)
    {
        Assert.False(Hl7PrimitiveTypes.IsMalformed("NM", value));
        Assert.False(Hl7PrimitiveTypes.IsMalformed("SI", value));
    }

    /// <summary>
    /// A datetime naming a real instant is accepted, at every precision the standard allows.
    /// </summary>
    [Theory]
    [InlineData("2024")]
    [InlineData("202401")]
    [InlineData("20240101")]
    [InlineData("2024010112")]
    [InlineData("202401011230")]
    [InlineData("20240101123045")]
    [InlineData("20240101123045.5")]
    [InlineData("20240101123045+0100")]
    [InlineData("20240101123045.5-0500")]
    public void AWellFormedTimestampIsNotReported(string value)
        => Assert.False(Hl7PrimitiveTypes.IsMalformedTimestamp("DTM", value));

    /// <summary>
    /// A value that is not a real instant is reported, including ones shaped exactly like a date.
    /// </summary>
    /// <remarks>
    /// The last two are the point of judging with a parser rather than a pattern: eight digits in the right
    /// places, naming a day that does not exist. Any regex describing <c>yyyyMMdd</c> accepts both.
    /// </remarks>
    [Theory]
    [InlineData("not-a-timestamp")]
    [InlineData("2024-01-01")]
    [InlineData("01/01/2024")]
    [InlineData("19850230")]
    [InlineData("19851301")]
    public void AValueThatIsNotARealInstantIsReported(string value)
        => Assert.True(Hl7PrimitiveTypes.IsMalformedTimestamp("DTM", value));

    /// <summary>
    /// <c>TM</c> is never judged by the <em>timestamp</em> check, which is the wrong instrument for it.
    /// </summary>
    /// <remarks>
    /// Load-bearing rather than an omission, and it stays so now that <see cref="Hl7PrimitiveTypes.IsMalformedTime"/>
    /// exists: <c>Hl7Parser.ParseTs</c> reads <c>1430</c> as the <em>year</em> 1430, so routing a time through
    /// it would accept nonsense and reject valid times. This case is what fails if the two are ever merged.
    /// </remarks>
    [Theory]
    [InlineData("1430")]
    [InlineData("143045")]
    [InlineData("143045.5")]
    [InlineData("2430")]
    public void ATimeIsNeverJudgedByTheTimestampCheck(string value)
        => Assert.False(Hl7PrimitiveTypes.IsMalformedTimestamp("TM", value));

    /// <summary>
    /// A well-formed time is accepted at every precision the standard allows.
    /// </summary>
    /// <remarks>
    /// <c>1430</c> leads deliberately: it is the value <c>ParseTs</c> would read as a year, so it is the one
    /// that proves this check is the time matcher and not the timestamp one wearing a different name.
    /// </remarks>
    [Theory]
    [InlineData("14")]
    [InlineData("1430")]
    [InlineData("143045")]
    [InlineData("143045.5")]
    [InlineData("143045.1234")]
    [InlineData("1430+0100")]
    [InlineData("143045.5-0500")]
    [InlineData("0000")]
    [InlineData("235959")]
    public void AWellFormedTimeIsNotReported(string value)
        => Assert.False(Hl7PrimitiveTypes.IsMalformedTime("TM", value));

    /// <summary>
    /// A value that is not a real time of day is reported, including ones shaped like one.
    /// </summary>
    /// <remarks>
    /// The range cases are the point of a matcher over a length check: <c>2430</c>, <c>1260</c> and
    /// <c>143061</c> are all four or six digits in the right places and none of them is a time.
    /// </remarks>
    [Theory]
    [InlineData("2430")]      // no 24th hour
    [InlineData("1260")]      // no 60th minute
    [InlineData("143061")]    // no 61st second
    [InlineData("1")]         // hour must be two digits
    [InlineData("14305")]     // an odd number of digits below the second
    [InlineData("14:30")]
    [InlineData("not-a-time")]
    [InlineData("1430+01")]   // an offset is four digits or absent
    public void AValueThatIsNotARealTimeIsReported(string value)
        => Assert.True(Hl7PrimitiveTypes.IsMalformedTime("TM", value));

    /// <summary>
    /// A type outside the time check's own list is never judged by it.
    /// </summary>
    [Theory]
    [InlineData("DTM")]
    [InlineData("DT")]
    [InlineData("NM")]
    [InlineData("ST")]
    [InlineData("")]
    public void AnUnjudgedTypeIsNeverReportedByTheTimeCheck(string baseType)
        => Assert.False(Hl7PrimitiveTypes.IsMalformedTime(baseType, "definitely not a time"));

    /// <summary>
    /// An absent value and HL7's explicit null are not judged as times either.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\"\"")]
    public void AnAbsentOrExplicitlyNullValueIsNotReportedAsATime(string? value)
        => Assert.False(Hl7PrimitiveTypes.IsMalformedTime("TM", value));

    /// <summary>
    /// A type outside the timestamp check's own list is never judged by it.
    /// </summary>
    [Theory]
    [InlineData("NM")]
    [InlineData("SI")]
    [InlineData("ST")]
    [InlineData("TS")]
    [InlineData("varies")]
    [InlineData("")]
    public void AnUnjudgedTypeIsNeverReportedByTheTimestampCheck(string baseType)
        => Assert.False(Hl7PrimitiveTypes.IsMalformedTimestamp(baseType, "definitely not a timestamp"));

    /// <summary>
    /// An absent value and HL7's explicit null are not judged as timestamps either.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\"\"")]
    public void AnAbsentOrExplicitlyNullValueIsNotReportedAsATimestamp(string? value)
    {
        Assert.False(Hl7PrimitiveTypes.IsMalformedTimestamp("DTM", value));
        Assert.False(Hl7PrimitiveTypes.IsMalformedTimestamp("DT", value));
    }

    #endregion
}
