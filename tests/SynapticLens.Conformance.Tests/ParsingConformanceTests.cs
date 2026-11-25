using SynapticLens.Conformance.Tests.Common;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Conformance.Tests;

/// <summary>
/// §2 — Parsing. Everything downstream (validation, ACK correlation, timing) reads what the parser produced,
/// so these guarantees underpin the rest of the spec.
/// </summary>
public class ParsingConformanceTests
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();

    private const string Adt =
        "MSH|^~\\&|SendApp|SendFac|RecvApp|RecvFac|20240101120000||ADT^A01|MSG00001|P|2.5\r"
        + "EVN|A01|20240101120000\r"
        + "PID|1||12345^^^MRN||Doe^John\r"
        + "PV1|1|I|WARD^101^A\r";

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    [Requirement(ConformanceRequirements.ParseSplitsOnSegmentTerminator)]
    public void AMessageSplitsIntoSegmentsAndAFileSplitsIntoMessages()
    {
        ParsedMessage single = _parser.Parse(Adt.Trim('\r'));
        Assert.NotNull(single.Segment("MSH"));
        Assert.NotNull(single.Segment("EVN"));
        Assert.NotNull(single.Segment("PID"));
        Assert.NotNull(single.Segment("PV1"));

        // A file of concatenated messages splits at each MSH.
        IReadOnlyList<ParsedMessage> many = _parser.ParseFile(Adt + Adt + Adt);
        Assert.Equal(3, many.Count);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ParseDerivesMsgTypeAndControlId)]
    public void MessageTypeAndControlIdAreDerivedAndExposed()
    {
        ParsedMessage msg = _parser.Parse(Adt.Trim('\r'));

        Assert.Equal("ADT^A01", msg.MsgType); // MSH-9
        Assert.Equal("MSG00001", msg.Segment("MSH")![10]); // MSH-10, echoed in ACKs
    }

    [Theory]
    [InlineData("2024", 2024, 1, 1, 0, 0)] // year
    [InlineData("202403", 2024, 3, 1, 0, 0)] // month
    [InlineData("20240315", 2024, 3, 15, 0, 0)] // day
    [InlineData("202403151230", 2024, 3, 15, 12, 30)] // minute
    [InlineData("20240315123045", 2024, 3, 15, 12, 30)] // second
    [InlineData("20240315123045.678", 2024, 3, 15, 12, 30)] // fractional second
    [Requirement(ConformanceRequirements.ParseTsAcceptsSupportedPrecisions)]
    public void ATimestampIsAcceptedAtEachSupportedPrecision(
        string ts, int year, int month, int day, int hour, int minute)
    {
        DateTimeOffset? parsed = Hl7Parser.ParseTs(ts);

        Assert.NotNull(parsed);
        Assert.Equal(year, parsed.Value.Year);
        Assert.Equal(month, parsed.Value.Month);
        Assert.Equal(day, parsed.Value.Day);
        Assert.Equal(hour, parsed.Value.Hour);
        Assert.Equal(minute, parsed.Value.Minute);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ParseTsHonoursTimezoneOffset)]
    public void ATimestampWithAnOffsetIsInterpretedAtThatOffsetNotLocalTime()
    {
        DateTimeOffset? plus = Hl7Parser.ParseTs("20240315123000+0530");
        DateTimeOffset? minus = Hl7Parser.ParseTs("20240315123000-0800");

        Assert.Equal(TimeSpan.FromHours(5.5), plus!.Value.Offset);
        Assert.Equal(TimeSpan.FromHours(-8), minus!.Value.Offset);
        // Same wall-clock reading, different instants — the offset must actually move the instant.
        Assert.NotEqual(plus.Value.UtcDateTime, minus.Value.UtcDateTime);
    }

    [Theory]
    [InlineData("NOTADATE")]
    [InlineData("")]
    [InlineData("20241315")] // month 13
    [Requirement(ConformanceRequirements.ParseTsRejectsMalformed)]
    public void AMalformedTimestampIsReportedUnparseableRatherThanCoerced(string ts)
        => Assert.Null(Hl7Parser.ParseTs(ts));

    [Fact]
    [Requirement(ConformanceRequirements.ParseDetectsEncodingCharacters)]
    public void SeparatorsAreTakenFromTheMessagesOwnMshRatherThanAssumed()
    {
        // A sender declaring '#' as the field separator and '$' as the component separator in MSH-1/MSH-2.
        ParsedMessage msg = _parser.Parse(
            "MSH#$~\\&#App#Fac#R#RF#20240101120000##ADT^A01#MSG1#P#2.5\rPID#1##12345$$$MRN");

        // The declared separators are the ones used — not the conventional '|' and '^'.
        Assert.Equal('#', msg.Encoding.Field);
        Assert.Equal('$', msg.Encoding.Component);
        Assert.Equal("App", msg.Segment("MSH")![3]); // fields split on '#'
        Assert.Equal("12345$$$MRN", msg.Segment("PID")![3]); // and PID-3 is one field, not four
    }

    /// <summary>
    /// A component read or written inside one repetition leaves the repetitions beside it intact.
    /// </summary>
    /// <remarks>
    /// Sourced because the hierarchy is HL7’s, not ours: the delimiters section gives the repetition
    /// separator the job of separating repetitions of a field, so components live *within* a repetition.
    /// Getting the order backwards is not cosmetic — it merged two identifiers into one on read, and on write
    /// it discarded every repetition after the first from the message being replayed.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ParseRepetitionsContainComponents)]
    public void ComponentAddressingAppliesWithinOneRepetition()
    {
        ParsedMessage msg = _parser.Parse(
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|MSG1|P|2.5\rPID|1||12345~98765^^^HOSP");

        // Two repetitions; the first is a bare identifier, the second carries an assigning authority.
        Assert.True(Hl7Path.TryParse("PID.3.1", out Hl7PathRef first));
        Assert.True(Hl7Path.TryParse("PID.3[2].1", out Hl7PathRef second));
        Assert.Equal("12345", Hl7Path.Get(msg, first));
        Assert.Equal("98765", Hl7Path.Get(msg, second));

        // And writing one leaves the other in place.
        Assert.Equal(
            "NEW~98765^^^HOSP",
            Hl7Path.ComputeFieldValue("12345~98765^^^HOSP", first, "NEW", msg.Encoding));
    }

    /// <summary>
    /// Reading a message and writing it back produces the same bytes.
    /// </summary>
    /// <remarks>
    /// The property everything downstream leans on without saying so: a Simulator replays what was captured, a
    /// Receiver files what arrived, and a promoted capture becomes a source. If a round trip altered the message
    /// — reordering repeated segments, normalising a delimiter the sender chose — the tool would be reporting on
    /// something other than the traffic it was given, and every other guarantee here would be about the wrong
    /// message.
    /// <para>
    /// The fixture is deliberately awkward: a non-default component separator declared in MSH-2, two OBX
    /// segments interleaved with an NTE so grouping cannot be reconstructed by sorting, and an empty trailing
    /// field. An encoder that rebuilt from the grouped view rather than document order, or that assumed the
    /// default delimiters, passes a tidier message and fails this one.
    /// </para>
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ParseRoundTripIsByteIdentical)]
    public void AParsedMessageReEncodesToTheBytesItWasReadFrom()
    {
        const string Awkward =
            "MSH|#~\\&|SendApp|SendFac|RecvApp|RecvFac|20240101120000||ORU#R01|MSG1|P|2.5\r"
            + "PID|1||12345###MRN\r"
            + "OBX|1|NM|HR||72|\r"
            + "NTE|1||interleaved\r"
            + "OBX|2|NM|SpO2||98|\r";

        Assert.Equal(Awkward, new Hl7Encoder().Encode(_parser.Parse(Awkward)));
    }

    [Theory] // what a damaged file or a misbehaving peer actually delivers; none of it may throw
    [Requirement(ConformanceRequirements.ParseAnswersAnyInput)]
    [InlineData("MSH|^~\\&|A|B|C|D|20240101+9999||ADT^A01|X|P|2.6\rOBR|1||||||20240101-9999")]
    [InlineData("MSH")]
    [InlineData("MSH|")]
    [InlineData("MSH|^~\\&")]
    [InlineData("\u000B\u001C\r")]
    [InlineData("PID|1\rMSH|^~\\&|A\rMSHX|B\rMSH\r")]
    [InlineData("MSHMSHMSH|||||||||||||||||||||||||")]
    public void AnyTextIsParsedWithoutAnException(string text)
    {
        _parser.Parse(text);
        _parser.ParseFile(text + "\r" + text);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ParseAnswersAnyInput)]
    public void AnUnreadableValueCostsOnlyItself()
    {
        IReadOnlyList<ParsedMessage> messages = _parser.ParseFile(
            "MSH|^~\\&|A|B|C|D|20240101120000||ADT^A01|M1|P|2.6\r"
            + "MSH|^~\\&|A|B|C|D|20240101+9999||ADT^A01|M2|P|2.6\r"
            + "MSH|^~\\&|A|B|C|D|20240101120000||ADT^A01|M3|P|2.6\r");

        Assert.Equal(["M1", "M2", "M3"], messages.Select(m => m.Field("MSH", 10)));
        Assert.Equal(DateTimeOffset.MinValue, messages[1].StartTime); // unreadable is "no timestamp", not a throw
    }

    [Fact]
    [Requirement(ConformanceRequirements.ParseFileSplitsAtSegmentBoundaries)]
    public void AValueEndingInMshDoesNotStartAMessage()
    {
        IReadOnlyList<ParsedMessage> messages = _parser.ParseFile(
            "MSH|^~\\&|A|B|C|D|20240101120000||ADT^A01|M1|P|2.6\rPID|1||XMSH|Doe\r"
            + "MSH|^~\\&|A|B|C|D|20240101120000||ADT^A01|M2|P|2.6\r");

        Assert.Equal(["M1", "M2"], messages.Select(m => m.Field("MSH", 10)));
        Assert.Equal("XMSH", messages[0].Field("PID", 3));
    }

    [Theory]
    [Requirement(ConformanceRequirements.ParseFieldSeparatorIsPrintablePunctuation)]
    [InlineData('#', '#')]
    [InlineData('!', '!')]
    [InlineData('M', '|')] // a letter would split the segment ids themselves
    [InlineData('7', '|')]
    [InlineData(' ', '|')]
    [InlineData('é', '|')]
    public void OnlyPrintablePunctuationIsTakenAsTheFieldSeparator(char written, char read)
        => Assert.Equal(read, _parser.Parse($"MSH{written}^~\\&{written}A{written}B").Encoding.Field);

    [Theory]
    [Requirement(ConformanceRequirements.ParseTsOffsetIsBounded)]
    [InlineData("20240101+1400", true)]
    [InlineData("20240101-1400", true)]
    [InlineData("20240101+1401", false)]
    [InlineData("20240101+9999", false)]
    [InlineData("20240101+0160", false)]
    [InlineData("20240101+-100", false)]
    [InlineData("00010101+0100", false)] // a legal offset carrying the instant before year 1
    public void ATimezoneOffsetIsFourDigitsWithinFourteenHours(string ts, bool readable)
        => Assert.Equal(readable, Hl7Parser.ParseTs(ts) is not null);

    [Theory]
    [Requirement(ConformanceRequirements.ParsePathIndexesAreBounded)]
    [InlineData("PID[999].999[999].999.999", true)]
    [InlineData("PID.1000", false)]
    [InlineData("PID[1000].3", false)]
    [InlineData("PID.3[1000]", false)]
    [InlineData("PID.3.1000", false)]
    [InlineData("PID.3.1.1000", false)]
    [InlineData("PID.0", false)]
    public void APathIndexIsFromOneToNineHundredNinetyNine(string path, bool parses)
        => Assert.Equal(parses, Hl7Path.TryParse(path, out _));

    #endregion
}
