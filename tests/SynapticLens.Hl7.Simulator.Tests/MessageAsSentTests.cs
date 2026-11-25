using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Simulator.Tests;

/// <summary>
/// <see cref="StreamInstance.AsSent"/> — a stored message rebuilt as a send carried it.
/// </summary>
public class MessageAsSentTests
{
    #region Non-Public Data Members

    // MSH-10 is M1.
    private const string Adt = "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|M1|P|2.5\rPID|1||1\r";

    private readonly ParsedMessage _stored = new Hl7Parser().Parse(Adt);

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void AnotherControlIdReplacesMsh10AndNothingElse()
        => Assert.Equal(
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|7K2QXA-1|P|2.5\rPID|1||1",
            StreamInstance.AsSent(_stored, "7K2QXA-1").Raw.TrimEnd('\r'));

    /// <summary>
    /// No id, or the id the message already carries, hands back the stored message itself — no re-encoding, so
    /// a verbatim stream's viewer shows exactly the bytes it holds.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("M1")]
    public void NoNewControlIdLeavesTheStoredMessage(string? controlId)
        => Assert.Same(_stored, StreamInstance.AsSent(_stored, controlId));

    #endregion
}
