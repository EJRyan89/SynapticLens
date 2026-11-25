using System.Text.RegularExpressions;
using SynapticLens.Core.Timing;

namespace SynapticLens.Core.Tests;

/// <summary>
/// The per-send identifier a replay writes into a spanned payload: its shape, and what makes it unique.
/// </summary>
/// <remarks>
/// The shape is pinned with an independent pattern rather than read back from the type, because the promise is
/// made to whoever receives the message — a character outside the set, or a value longer than twenty, would be
/// a defect on the far end of the wire whatever the generator believed it was producing.
/// </remarks>
public partial class SendIdentifiersTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    // Six upper-case base-36 characters, a hyphen, and a send number from 1 with no leading zero.
    [GeneratedRegex("^[0-9A-Z]{6}-[1-9][0-9]*$", RegexOptions.CultureInvariant)]
    private static partial Regex Shape();

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void IdentifiersNumberEverySendOfOneRunFromOne()
    {
        SendIdentifiers ids = new();

        string first = ids.Next();
        string second = ids.Next();
        string third = ids.Next();

        Assert.Equal($"{ids.RunId}-1", first);
        Assert.Equal($"{ids.RunId}-2", second);
        Assert.Equal($"{ids.RunId}-3", third);
    }

    [Fact]
    public void AnIdentifierIsAlphanumericWithOneHyphenAndFitsTwentyCharacters()
    {
        SendIdentifiers ids = new();

        string id = ids.Next();

        Assert.Matches(Shape(), id);
        Assert.InRange(id.Length, 1, 20);
    }

    /// <summary>
    /// Two runs draw different run ids, so a restarted stream — or two streams released on one Start All epoch
    /// against the same receiver — does not repeat the identifiers another run already sent.
    /// </summary>
    /// <remarks>
    /// Drawn at random, so this can in principle collide: one chance in 36⁶ per pair, about 2 × 10⁻⁹ — far below
    /// any rate at which a flaky test would be noticed, and the property worth pinning is that the id is drawn
    /// per run rather than fixed.
    /// </remarks>
    [Fact]
    public void EachRunDrawsItsOwnRunId()
    {
        SendIdentifiers a = new();
        SendIdentifiers b = new();

        Assert.NotEqual(a.RunId, b.RunId);
        Assert.NotEqual(a.Next(), b.Next());
    }

    #endregion
}
