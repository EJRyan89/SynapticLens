namespace SynapticLens.Api.Tests;

/// <summary>
/// What <see cref="LocalUserPath.From"/> admits and what it keeps.
/// </summary>
public class LocalUserPathTests
{
    #region Test Methods

    /// <summary>
    /// A blank request field names no path, so it yields no value — which is how the library reads "no folder
    /// configured" and the import reads "no file given".
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    public void ABlankPathIsNoPath(string? path)
        => Assert.Null(LocalUserPath.From(path));

    /// <summary>
    /// The value is the user's path exactly as sent: the type declares where it came from, and changing it on the
    /// way through would open something other than what the user chose.
    /// </summary>
    [Theory]
    [InlineData("/Users/someone/HL7 library")]
    [InlineData(@"C:\HL7\library")]
    [InlineData(" padded/folder ")]
    [InlineData("../relative/messages.hl7")]
    public void APathIsKeptExactlyAsGiven(string path)
        => Assert.Equal(path, LocalUserPath.From(path)!.Value);

    #endregion
}
