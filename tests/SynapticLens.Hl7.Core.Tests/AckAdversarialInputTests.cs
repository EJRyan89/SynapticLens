using System.Text;
using CsCheck;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// Both ends of an acknowledgement against a peer that writes anything: reading one never throws, and building one
/// for any inbound message yields an acknowledgement that parses and answers the message it was built for.
/// </summary>
public class AckAdversarialInputTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    private static string Visible(string text)
        => text.Replace("\r", "<CR>", StringComparison.Ordinal);

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void AckParserAnswersAnyBytes()
        => Fuzz.Check(
            Hl7Gen.AnyBytes,
            bytes => Assert.True(Enum.IsDefined(AckParser.Parse(bytes))),
            Convert.ToHexString);

    [Fact]
    public void AnAcknowledgementIsBuiltForAnyInboundMessage()
        => Fuzz.Check(
            Gen.Select(
                // An inbound message is always text decoded from bytes, which cannot hold half a surrogate pair —
                // the decoder has already replaced it. Generating one here would test a message no peer can send.
                Hl7Gen.Mutated.Select(text => Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text))),
                Gen.OneOf(AckCode.AA, AckCode.AE, AckCode.AR)),
            input =>
            {
                (string text, AckCode code) = input;
                ParsedMessage inbound = new Hl7Parser().Parse(text);
                byte[] built = AckBuilder.Build(inbound, code);

                // A peer can read it: it states the code it was built with, and its MSA answers the inbound MSH-10.
                Assert.Equal(code, AckParser.Parse(built));
                ParsedMessage ack = new Hl7Parser().Parse(Encoding.UTF8.GetString(built));
                Assert.Equal(inbound.Field(Hl7Segments.Msh, 10), ack.Field(Hl7Segments.Msa, 2));
            },
            input => Visible(input.Item1));

    [Fact]
    public void AnAcknowledgementIsBuiltForTheUnparseableStandIn()
    {
        ParsedMessage standIn = new(0, "garbage", new Dictionary<string, List<string[]>>(), string.Empty,
            DateTimeOffset.UtcNow, null, null, 7);

        Assert.Equal(AckCode.AR, AckParser.Parse(AckBuilder.Build(standIn, AckCode.AR)));
    }

    #endregion
}
