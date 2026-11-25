using CsCheck;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// A parsed message re-encodes to the text it was read from — the promise a replay and a promoted capture both
/// rest on — for every well-formed message under every legal delimiter set, not only the examples someone wrote.
/// </summary>
public class RoundTripPropertyTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    private static string Visible(string text)
        => text.Replace("\r", "<CR>", StringComparison.Ordinal);

    private static IEnumerable<string> Shape(ParsedMessage message)
        => message.OrderedSegments.Select(s => string.Join('\u0001', s.Fields));

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void AWellFormedMessageReEncodesToItsOwnText()
        => Fuzz.Check(
            Hl7Gen.WellFormed,
            text => Assert.Equal(text, new Hl7Encoder().Encode(new Hl7Parser().Parse(text))),
            Visible);

    [Fact]
    public void ReParsingTheEncodingYieldsTheSameStructure()
        => Fuzz.Check(
            Hl7Gen.WellFormed,
            text =>
            {
                ParsedMessage first = new Hl7Parser().Parse(text);
                ParsedMessage second = new Hl7Parser().Parse(new Hl7Encoder().Encode(first));
                Assert.Equal(Shape(first), Shape(second));
                Assert.Equal(first.Encoding, second.Encoding);
            },
            Visible);

    [Fact]
    public void AFileOfWellFormedMessagesSplitsIntoExactlyThoseMessages()
        => Fuzz.Check(
            Hl7Gen.WellFormedWith(Hl7Gen.Delimiters.Standard).Array[1, 5],
            messages =>
            {
                IReadOnlyList<ParsedMessage> parsed = new Hl7Parser().ParseFile(string.Concat(messages));
                Assert.Equal(messages, parsed.Select(m => new Hl7Encoder().Encode(m)));
            },
            messages => Visible(string.Join("\n---\n", messages)));

    [Theory] // a later line whose id reads as MSH is re-encoded as written, not rebuilt as a header
    [InlineData("MSH|^~\\&|A\rMSHX|B\r")] // the id is three characters, so "MSHX" is an MSH whose token is longer
    [InlineData("MSH|^~\\&|A\rMSH\r")] // an MSH with no separator at all
    [InlineData("MSH|^~\\&|A\rMSH|\r")] // ...and one with a separator and nothing after it
    public void ALaterMshLineIsReEncodedAsItWasWritten(string text)
        => Assert.Equal(text, new Hl7Encoder().Encode(new Hl7Parser().Parse(text)));

    #endregion
}
