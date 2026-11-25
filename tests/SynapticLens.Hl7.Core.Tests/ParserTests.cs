using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Core.Tests.Common;

namespace SynapticLens.Hl7.Core.Tests;

public class ParserTests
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
    public void ParsesSingleMessageFieldsAndTimestamp()
    {
        ParsedMessage msg = _parser.Parse(Fixtures.ValidAdt.Trim('\r'));
        Assert.Equal("ADT^A01", msg.MsgType);
        Assert.Equal("SendApp", msg.Segment(Hl7Segments.Msh)![3]); // MSH-3
        Assert.Equal(new DateTimeOffset(2024, 1, 1, 12, 0, 0, TimeSpan.Zero), msg.StartTime);
        Assert.Equal("Doe^John", msg.Segment(Hl7Segments.Pid)![5]);
    }

    [Theory]
    [InlineData("\r")]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void SplitsMultiMessageAcrossLineEndingVariants(string eol)
    {
        string content = Fixtures.TwoDevices.Replace("\r", eol);
        IReadOnlyList<ParsedMessage> msgs = _parser.ParseFile(content);
        Assert.Equal(2, msgs.Count);
        Assert.Equal("DeviceA", msgs[0].Segment(Hl7Segments.Msh)![3]);
        Assert.Equal("DeviceB", msgs[1].Segment(Hl7Segments.Msh)![3]);
    }

    [Fact]
    public void FileWithoutMshYieldsNoMessages()
        => Assert.Empty(_parser.ParseFile("PID|1||x\rNTE|1|note\r"));

    #endregion
}
