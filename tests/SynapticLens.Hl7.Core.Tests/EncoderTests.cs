using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Core.Tests.Common;

namespace SynapticLens.Hl7.Core.Tests;

public class EncoderTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void RoundtripIsByteIdentical()
    {
        Hl7Parser parser = new();
        Hl7Encoder encoder = new();
        string original = Fixtures.ValidAdt; // ends each segment with \r
        ParsedMessage msg = parser.Parse(original.Trim('\r'));
        Assert.Equal(original, encoder.Encode(msg));
    }

    [Fact]
    public void RoundtripPreservesCustomFieldSeparator()
    {
        Hl7Parser parser = new();
        Hl7Encoder encoder = new();
        string raw = "MSH#$~\\&#App#Fac#R#F#20240101010101##ADT^A01#M1#P#2.5\rPID#1##X\r";
        ParsedMessage msg = parser.Parse(raw.Trim('\r'));
        Assert.Equal(raw, encoder.Encode(msg));
    }

    #endregion
}
