using CsCheck;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// The parser against input nobody wrote carefully: it answers every string, and what it cannot read it reports
/// as unread rather than throwing.
/// </summary>
/// <remarks>
/// A throw here is not local. <c>ParseFile</c> runs over a whole import, so one message a parser cannot answer
/// for fails every message beside it; on the Receiver it turns a readable message into a rejection. The
/// properties run over <see cref="Hl7Gen"/>'s damaged and structureless inputs; the named cases below them are
/// counterexamples the properties found, kept so the gate knows them by name.
/// </remarks>
public class ParserAdversarialInputTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    private static string Visible(string text)
        => text.Replace("\r", "<CR>", StringComparison.Ordinal).Replace("\n", "<LF>", StringComparison.Ordinal);

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void ParseAnswersAnyDamagedMessage()
        => Fuzz.Check(Hl7Gen.Mutated, text => new Hl7Parser().Parse(text), Visible);

    [Fact]
    public void ParseAnswersAnyText()
        => Fuzz.Check(Hl7Gen.AnyText, text => new Hl7Parser().Parse(text), Visible);

    [Fact]
    public void ParseFileAnswersAnyRunOfDamagedMessages()
        => Fuzz.Check(
            Hl7Gen.Mutated.Array[1, 4].Select(messages => string.Concat(messages)),
            text => new Hl7Parser().ParseFile(text),
            Visible);

    [Fact]
    public void ParseTsAnswersAnyTimestamp()
        => Fuzz.Check(Hl7Gen.Timestamp, ts => Hl7Parser.ParseTs(ts));

    [Fact]
    public void ParseTsAnswersAnyText()
        => Fuzz.Check(Hl7Gen.AnyText, ts => Hl7Parser.ParseTs(ts), Visible);

    [Theory] // offsets a DateTimeOffset cannot hold; reading one must not throw ArgumentOutOfRangeException
    [InlineData("20240101+9999")]
    [InlineData("20240101-9999")]
    [InlineData("20240101+1500")]
    [InlineData("20240101-1401")]
    public void AnOffsetBeyondFourteenHoursIsUnreadable(string ts)
        => Assert.Null(Hl7Parser.ParseTs(ts));

    [Theory] // a minute field is under sixty; "+0160" is not an hour and a minute, it is nothing
    [InlineData("20240101+0160")]
    [InlineData("20240101-0099")]
    public void AnOffsetWithSixtyOrMoreMinutesIsUnreadable(string ts)
        => Assert.Null(Hl7Parser.ParseTs(ts));

    [Theory] // four digits after the sign, and digits only — int parsing accepts a sign of its own
    [InlineData("2024+-100")]
    [InlineData("20240101+-100")]
    [InlineData("20240101+ 100")]
    [InlineData("20240101+٠١٠٠")] // Arabic-Indic digits, which char.IsDigit admits
    public void AnOffsetThatIsNotFourDigitsIsUnreadable(string ts)
        => Assert.Null(Hl7Parser.ParseTs(ts));

    [Theory] // a legal offset that moves the instant outside what DateTimeOffset represents
    [InlineData("00010101+0100")]
    [InlineData("00010101000000+1400")]
    [InlineData("99991231235959-1400")]
    [InlineData("99991231235959-0001")]
    public void AnInstantOutsideTheRepresentableRangeIsUnreadable(string ts)
        => Assert.Null(Hl7Parser.ParseTs(ts));

    [Theory] // the earliest representable instant is itself readable — the range check excludes only what is before it
    [InlineData("0001")]
    [InlineData("00010101000000+0000")]
    [InlineData("00010101000000-0000")]
    public void TheEarliestRepresentableInstantIsRead(string ts)
        => Assert.Equal(DateTimeOffset.MinValue, Hl7Parser.ParseTs(ts));

    [Theory] // the boundary itself is legal, both ways
    [InlineData("20240101+1400", 14, 0)]
    [InlineData("20240101-1400", -14, 0)]
    [InlineData("20240101+0559", 5, 59)]
    public void AnOffsetAtTheBoundaryIsRead(string ts, int hours, int minutes)
        => Assert.Equal(new TimeSpan(hours, minutes, 0), Hl7Parser.ParseTs(ts)!.Value.Offset);

    [Fact]
    public void AnUnreadableMsh7DoesNotCostTheMessage()
    {
        ParsedMessage message = new Hl7Parser().Parse(
            "MSH|^~\\&|A|B|C|D|20240101+9999||ADT^A01|X1|P|2.6\rPID|1||42\r");

        Assert.Equal(DateTimeOffset.MinValue, message.StartTime); // the documented "no timestamp" sentinel
        Assert.Equal("42", message.Field("PID", 3));
    }

    [Fact]
    public void AnUnreadableTimestampInOneMessageDoesNotCostTheFile()
    {
        IReadOnlyList<ParsedMessage> messages = new Hl7Parser().ParseFile(
            "MSH|^~\\&|A|B|C|D|20240101120000||ADT^A01|X1|P|2.6\r"
            + "MSH|^~\\&|A|B|C|D|20240101+9999||ADT^A01|X2|P|2.6\r"
            + "MSH|^~\\&|A|B|C|D|20240101120000||ADT^A01|X3|P|2.6\r");

        Assert.Equal(["X1", "X2", "X3"], messages.Select(m => m.Field("MSH", 10)));
    }

    [Fact]
    public void AFieldSeparatorThatCannotDelimitReadsAsTheDefaults()
    {
        // A letter or digit would split the segment ids; the rest are not characters a sender chose — U+FFFD is
        // what a corrupted byte decodes to. Written as a loop because a lone surrogate does not survive
        // InlineData's serialisation.
        foreach (char separator in "M1 \u0001\u007F�\uD800é")
        {
            ParsedMessage message = new Hl7Parser().Parse(
                $"MSH{separator}|^~\\&|A|B|C|D|20240101||ACK|X1|P|2.6\rMSA|AA|X1\r");

            Assert.Equal(EncodingChars.Default, message.Encoding);
            Assert.Equal("AA", message.Field("MSA", 1)); // the rest of the message is still read
        }
    }

    [Fact]
    public void EveryPrintableAsciiPunctuationCharacterCanBeTheFieldSeparator()
    {
        foreach (char separator in "!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~")
        {
            Assert.Equal(separator, new Hl7Parser().Parse($"MSH{separator}^~\\&{separator}A").Encoding.Field);
        }
    }

    [Fact]
    public void AValueEndingInMshDoesNotStartAMessage()
    {
        // The split is at a segment boundary; "…MSH|" inside a segment is a value followed by a field separator.
        IReadOnlyList<ParsedMessage> messages = new Hl7Parser().ParseFile(
            "MSH|^~\\&|A|B|C|D|20240101120000||ADT^A01|X1|P|2.6\rPID|1||XMSH|Doe\r");

        ParsedMessage only = Assert.Single(messages);
        Assert.Equal("XMSH", only.Field("PID", 3));
        Assert.Equal("Doe", only.Field("PID", 4));
    }

    #endregion
}
