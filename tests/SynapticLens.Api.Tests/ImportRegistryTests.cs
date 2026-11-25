using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api.Tests;

public class ImportRegistryTests
{
    #region Non-Public Data Members

    private readonly ImportRegistry _registry = new();

    // The IPEC reference message's own MSH-21 — enough for a message to claim IPEC, and nothing else about it.
    private const string ClaimsIpec =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R42^ORU_R01|MSG1|P|2.6|||AL|NE|||||"
        + "IHE_PCD_010^IHEPCD^1.3.6.1.4.1.19376.1.6.1.10.1^ISO\rPID|1||X";

    private static readonly Hl7Standard ItiCommonV26 =
        new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.ItiCommon)]);

    #endregion

    #region Non-Public Properties/Methods

    private ImportEntry Add(string name)
        => _registry.Add(name, [], [], ItiCommonV26);

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void AddAssignsUniqueIdAndReturnsEntry()
    {
        ImportEntry a = Add("a");
        ImportEntry b = Add("b");
        Assert.NotEqual(a.SourceId, b.SourceId);
        Assert.Equal("a", a.Name);
        Assert.False(string.IsNullOrEmpty(a.SourceId));
    }

    [Fact]
    public void GetReturnsTheAddedEntry()
    {
        ImportEntry e = Add("x");
        Assert.Same(e, _registry.Get(e.SourceId));
    }

    [Fact]
    public void GetUnknownReturnsNull()
        => Assert.Null(_registry.Get("nope"));

    [Fact]
    public void ListReturnsEveryEntry()
    {
        Add("a");
        Add("b");
        Assert.Equal(2, _registry.List().Count);
    }

    [Fact]
    public void RemoveDeletesEntry()
    {
        ImportEntry e = Add("x");
        Assert.True(_registry.Remove(e.SourceId));
        Assert.Null(_registry.Get(e.SourceId));
    }

    [Fact]
    public void RemoveUnknownReturnsFalse()
        => Assert.False(_registry.Remove("nope"));

    /// <summary>
    /// Every change to the library is announced, and nothing else is.
    /// </summary>
    /// <remarks>
    /// The library is app-global and each workspace's Sources list is a copy of it, so a list that is not told
    /// goes stale the moment another tab adds a source. A remove that found nothing changed nothing, and an
    /// announcement for it would send every open list to re-read for no reason.
    /// </remarks>
    [Fact]
    public void AnAddAndARemoveAreAnnouncedAndARemoveOfNothingIsNot()
    {
        int changes = 0;
        _registry.Changed += () => changes++;

        ImportEntry e = Add("x");
        Assert.Equal(1, changes);

        _registry.Remove(e.SourceId);
        Assert.Equal(2, changes);

        _registry.Remove("nope");
        Assert.Equal(2, changes);
    }

    /// <summary>
    /// A source's unhonoured-target record survives being read back, by id and in the listing.
    /// </summary>
    /// <remarks>
    /// The round trip is the whole mechanism: the library row reads its counts from <c>List</c>, so a shortfall
    /// that did not survive registration would leave the row saying exactly what it said before — the counts
    /// with nothing to qualify them. Asserted here rather than only through the endpoints because this is the
    /// storage the endpoints depend on.
    /// </remarks>
    [Fact]
    public void ATargetShortfallIsKeptWithTheEntry()
    {
        Hl7Standard shortOfIt = new(Hl7Version.V26, [new AppliedProfile("pcd-not-a-profile")]);
        TargetWarning warning = Assert.Single(shortOfIt.TargetWarnings());
        ImportEntry entry = _registry.Add("x", [], [], shortOfIt);

        Assert.Equal([warning], _registry.Get(entry.SourceId)!.TargetWarnings);
        Assert.Equal([warning], Assert.Single(_registry.List()).TargetWarnings);

        // And a source registered under a target honoured in full carries none, so the record means something
        // when it is there.
        Assert.Empty(Add("y").TargetWarnings);
    }

    /// <summary>
    /// A source keeps the target its counts were reached under, so a row can say what its error count is a
    /// verdict against.
    /// </summary>
    [Fact]
    public void TheRegisteringTargetIsKeptWithTheEntry()
    {
        ImportEntry entry = Add("x");

        Assert.Equal(ItiCommonV26, _registry.Get(entry.SourceId)!.Standard);
    }

    /// <summary>
    /// The target a set claims is read once, when it is registered, from its own messages.
    /// </summary>
    /// <remarks>
    /// Whatever it was registered under: the claim is a fact about the messages, and the point of offering it is
    /// that it can differ from the registering target.
    /// </remarks>
    [Fact]
    public void TheTargetTheMessagesClaimIsReadWhenTheyAreRegistered()
    {
        ParsedMessage message = new Hl7Parser().Parse(ClaimsIpec);

        ImportEntry claiming = _registry.Add("ipec", [message], [], ItiCommonV26);

        Hl7Standard claimed = Assert.IsType<Hl7Standard>(claiming.ClaimedTarget);
        Assert.Equal(["pcd-ipec"], claimed.Profiles.Select(p => p.ProfileId));
        Assert.Null(Add("empty").ClaimedTarget);
    }

    #endregion
}
