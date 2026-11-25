using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

public class DetectEncodingTests
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void NonMshOrTooShortInputUsesDefaultEncoding()
    {
        Assert.Equal(EncodingChars.Default, _parser.Parse("MSH|^~").Encoding); // fewer than 8 chars
        Assert.Equal(EncodingChars.Default, _parser.Parse("PIDX|1|2|3|4").Encoding); // not an MSH
    }

    [Fact]
    public void DetectsEncodingFromAnEightCharMshHeader()
        // Exactly 8 chars with a non-default field separator '*' — must be detected, not defaulted.
        => Assert.Equal('*', _parser.Parse("MSH*ab*c").Encoding.Field);

    #endregion
}
