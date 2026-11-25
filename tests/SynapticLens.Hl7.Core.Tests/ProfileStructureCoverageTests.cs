using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// The greedy matcher places every message shape the embedded structures themselves describe, and rejects
/// shapes they do not.
/// </summary>
/// <remarks>
/// This is what <c>Profile-SegmentOrder</c> rests on. Reporting an unplaced segment as an <em>Error</em> claims
/// that failing to place means the message is wrong rather than that the matcher ran out of shapes it covers —
/// and <c>IheMessageProfile.TryPlaceSegments</c> is deliberately greedy and does not backtrack, so that claim
/// needed evidence rather than an argument.
/// <para>
/// The evidence is a generator written <b>independently of the matcher</b>: it walks a profile's structure
/// emitting the segment names a message would carry, where <c>Consume</c> walks the same structure consuming
/// them. A shared misreading is the failure mode a self-checking test cannot see, which is why the two halves
/// are written from opposite directions rather than sharing a traversal.
/// </para>
/// <para>
/// <b>The corpus is bounded by the publisher's own cardinality, and that is load-bearing.</b> Written first
/// without it — every node taken up to twice — this reported 161 unplaceable shapes, all in [PCD-03]. They were
/// real strands and none of them was admissible: a second <c>ORDER_DETAIL_SUPPLEMENT</c> instance, which the
/// profile caps at <c>0..1</c>, whose opening <c>NTE</c> had already been eaten by the optional trailing
/// <c>NTE</c> of the preceding <c>COMPONENTS</c> group, stranding its <c>RXR</c>. So the wider claim is simply
/// false, and <c>IheStructureNode.MaxOccurrences</c> exists to state the narrower one — cardinality remains
/// unchecked as a rule; it is read here only to know which shapes a profile admits.
/// </para>
/// <para>
/// That strand is worth keeping in mind rather than filing away: it is precisely the shape greedy matching
/// without backtracking cannot handle, and it is inaccessible today only because no embedded profile lets that
/// group repeat. A profile that does would make it reachable by a conformant message — and this test is what
/// fails on the day one arrives, rather than <c>Profile-SegmentOrder</c> quietly reporting a good message.
/// </para>
/// <para>
/// A unit test rather than a conformance one, by <c>RequirementSource</c>'s third question: no external
/// document mandates that <em>our</em> matcher cover these shapes. The externally-sourced claim — the
/// publisher's own reference messages placing — is
/// <c>ValidationProfileConformanceTests.EveryPublishedReferenceMessageIsPlacedAgainstItsOwnStructure</c>.
/// </para>
/// </remarks>
public class ProfileStructureCoverageTests
{
    #region Non-Public Data Members

    private const int SequencesPerProfile = 2000;

    private const uint Seed = 20260808;

    // Measured at 22,422 of 25,841 — 87% — when this landed. Half is the floor because a transposition does not
    // always produce an invalid order: a repeating group can absorb one legitimately, and two adjacent optional
    // positions may be interchangeable. So what this pins is that the matcher is order-sensitive at all, not how
    // sensitive it is, and the headroom is deliberate.
    private const int MinimumTranspositionsRejectedPercent = 50;

    private const string NotSupportedUsage = "X";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// A deterministic source of choices, so the corpus is the same on every machine and every run.
    /// </summary>
    /// <remarks>
    /// Written here rather than taken from <see cref="Random"/>, whose seeded sequence is explicitly not
    /// guaranteed stable across .NET versions — a corpus that silently changes under the test is one whose green
    /// run says less each time the runtime moves.
    /// </remarks>
    private sealed class Choices
    {
        #region Non-Public Data Members

        private uint _state;

        #endregion

        #region Non-Public Properties/Methods

        private uint Next()
        {
            _state ^= _state << 13;
            _state ^= _state >> 17;
            _state ^= _state << 5;
            return _state;
        }

        #endregion

        #region Public Interface

        public Choices(uint seed)
            => _state = seed;

        /// <summary>
        /// Whether a one-in-<paramref name="percent"/> choice falls this way.
        /// </summary>
        public bool Chance(int percent)
            => Next() % 100 < (uint)percent;

        /// <summary>
        /// An index below <paramref name="count"/>.
        /// </summary>
        public int Below(int count)
            => (int)(Next() % (uint)count);

        #endregion
    }

    /// <summary>
    /// Emits the segment names a message built from this part of the structure would carry, in order.
    /// </summary>
    private static void Emit(IReadOnlyList<IheStructureNode> nodes, Choices choices, List<string> into)
    {
        foreach (IheStructureNode node in nodes)
        {
            // A position the profile marks unsupported is one a conformant message does not fill, so the corpus
            // does not contain it. The matcher would consume it anyway — that is how the usage rule gets to
            // report it as unsupported *here* — which is a different guarantee and not this one.
            if (node.Children is null && string.Equals(node.Usage, NotSupportedUsage, StringComparison.Ordinal))
            {
                continue;
            }

            int occurrences = node.Required || choices.Chance(50) ? 1 : 0;
            if (occurrences == 1 && node.MaxOccurrences is null or > 1 && choices.Chance(35))
            {
                occurrences = 2;
            }

            for (int i = 0; i < occurrences; i++)
            {
                if (node.Children is null)
                {
                    into.Add(node.SegmentName!);
                }
                else
                {
                    Emit(node.Children, choices, into);
                }
            }
        }
    }

    /// <summary>
    /// The same sequence with one neighbouring pair of unlike segments swapped, or null where there is none.
    /// </summary>
    private static string[]? Transpose(IReadOnlyList<string> ids, Choices choices)
    {
        int[] boundaries =
        [
            .. Enumerable.Range(0, Math.Max(ids.Count - 1, 0))
                .Where(i => !string.Equals(ids[i], ids[i + 1], StringComparison.Ordinal)),
        ];

        if (boundaries.Length == 0)
        {
            return null;
        }

        int at = boundaries[choices.Below(boundaries.Length)];
        string[] swapped = [.. ids];
        (swapped[at], swapped[at + 1]) = (swapped[at + 1], swapped[at]);
        return swapped;
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// Every shape the structures describe places, and transposing one neighbouring pair mostly stops it.
    /// </summary>
    /// <remarks>
    /// Asserted as a pair because it is the pair that is the guarantee, and neither half constrains the matcher
    /// alone: one that always succeeded would satisfy the first, one that always failed would satisfy the
    /// second. Together they say the matcher answers the question rather than a constant.
    /// </remarks>
    [Fact]
    public void TheMatcherPlacesWhatTheStructuresDescribeAndRejectsWhatTheyDoNot()
    {
        List<string> unplaceable = [];
        int transposed = 0;
        int transposedRejected = 0;

        foreach (IheMessageProfile profile in IheMessageProfiles.All)
        {
            Choices choices = new(Seed);
            for (int i = 0; i < SequencesPerProfile; i++)
            {
                List<string> ids = [];
                Emit(profile.Structure, choices, ids);
                if (ids.Count == 0)
                {
                    continue;
                }

                if (!profile.TryPlaceSegments(ids, out _, out int stoppedAt))
                {
                    unplaceable.Add(
                        $"{profile.ProfileId} {profile.MessageType} stopped at index {stoppedAt}: "
                        + string.Join(' ', ids));
                }

                if (Transpose(ids, choices) is not string[] swapped)
                {
                    continue;
                }

                transposed++;
                if (!profile.TryPlaceSegments(swapped, out _, out _))
                {
                    transposedRejected++;
                }
            }
        }

        Assert.True(
            unplaceable.Count == 0,
            $"{unplaceable.Count} shapes the structures describe did not place, e.g.\n"
            + string.Join('\n', unplaceable.Take(3)));

        // Non-vacuity, and the reason the corpus size is asserted too: "0 of 0 failed" is what a generator that
        // emitted nothing would report, and it would satisfy the first assertion perfectly.
        Assert.True(transposed > 1000, $"only {transposed} transposable sequences were generated");
        Assert.True(
            transposedRejected * 100 >= transposed * MinimumTranspositionsRejectedPercent,
            $"only {transposedRejected} of {transposed} transposed sequences were rejected");
    }

    /// <summary>
    /// The structure carries the publisher's own upper bounds, unbounded positions included.
    /// </summary>
    /// <remarks>
    /// Pinned directly because the corpus above only half-covers it. Reading every bound as unbounded is caught
    /// — that is the wider claim, and it fails with 161 unplaceable shapes — but reading every bound as
    /// <c>1</c> is not: the corpus simply stops containing repeated positions, the assertions still pass, and
    /// the guarantee quietly shrinks to the shapes nobody repeats. Expectations are the published values as
    /// literals, read from [PCD-01]'s own structure: <c>MSH</c> once, <c>SFT</c> and <c>DSC</c> never,
    /// <c>UAC</c> at most once, and <c>PATIENT_RESULT</c> without limit.
    /// </remarks>
    [Fact]
    public void TheStructureCarriesThePublishersUpperBounds()
    {
        IheMessageProfile dec = Assert.Single(
            IheMessageProfiles.FindAll(IheProfileCatalogue.PcdDec, "ORU^R01^ORU_R01"));

        Assert.Equal([1, 0, 1, null, 0], dec.Structure.Select(n => n.MaxOccurrences));
        Assert.Equal(
            [Hl7Segments.Msh, Hl7Segments.Sft, "UAC", null, "DSC"],
            dec.Structure.Select(n => n.SegmentName));
    }

    /// <summary>
    /// The corpus covers every embedded profile, so a profile added later is covered the moment it ships.
    /// </summary>
    /// <remarks>
    /// The guarantee above ranges over <see cref="IheMessageProfiles.All"/> rather than a list someone
    /// remembered to extend, and this is what stops that ranging over an empty set — which every assertion in
    /// it would pass.
    /// </remarks>
    [Fact]
    public void EveryEmbeddedProfileContributesShapesToTheCorpus()
    {
        Choices choices = new(Seed);

        Assert.All(IheMessageProfiles.All, profile =>
        {
            List<string> ids = [];
            Emit(profile.Structure, choices, ids);
            Assert.NotEmpty(ids);
        });

        Assert.True(IheMessageProfiles.Count >= 13, $"only {IheMessageProfiles.Count} profiles embedded");
    }

    #endregion
}
