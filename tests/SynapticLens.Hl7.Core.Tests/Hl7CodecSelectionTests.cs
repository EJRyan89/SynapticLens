using SynapticLens.Core.Models;
using SynapticLens.Hl7.Core.Codecs;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// Every <see cref="Protocol"/> gets its own codec.
/// </summary>
/// <remarks>
/// The sibling of <c>TransportFactoryTests</c>, and for the same reason: <see cref="Hl7Codecs.For"/> ends in a
/// default arm that resolves TCP framing, so a protocol added to the enum and forgotten here would silently get
/// MLLP. Both switches key off the same enum, so both need the guard; the analyzer rule that would have caught
/// it does not fit the codebase's other switches and is off, with that reason recorded in <c>.editorconfig</c>.
/// </remarks>
public class Hl7CodecSelectionTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void EveryProtocolMapsToACodecOfItsOwn()
    {
        Protocol[] protocols = Enum.GetValues<Protocol>();

        string[] codecs =
        [
            .. protocols.Select(p =>
                Hl7Codecs.For(new TransportOptions { Protocol = p, Framing = Framing.Mllp }).GetType().Name),
        ];

        Assert.Equal(protocols.Length, codecs.Distinct(StringComparer.Ordinal).Count());
    }

    #endregion
}
