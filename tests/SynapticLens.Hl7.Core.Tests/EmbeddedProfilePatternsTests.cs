using System.Text.RegularExpressions;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// Every format pattern an embedded profile carries is matched in linear time, with no wall-clock limit.
/// </summary>
/// <remarks>
/// The two go together. A backtracking engine needs a match timeout to stop a pathological pattern stalling
/// validation, and a timeout makes the verdict depend on how busy the machine is: a thread descheduled
/// mid-match throws, where the same message validates clean on an idle one. The non-backtracking engine
/// cannot stall, so the timeout has nothing left to guard and only the load-dependence remains. The expected
/// values are written out here rather than read from <see cref="IheMessageProfiles"/>, so the test pins the
/// decision instead of restating whatever the loader does.
/// </remarks>
public class EmbeddedProfilePatternsTests
{
    #region Non-Public Properties/Methods

    /// <summary>
    /// Every format leaf in every assertion and predicate condition the embedded profiles state, at segment,
    /// definition and data type scope.
    /// </summary>
    private static IEnumerable<IheAssertion> FormatLeaves()
    {
        IEnumerable<IheAssertion> roots = IheMessageProfiles.All.SelectMany(p =>
            new[] { p.Constraints, p.DefinitionConstraints, p.DatatypeConstraints }
                .SelectMany(d => d.Values).SelectMany(l => l).Select(c => c.Assertion)
                .Concat(new[] { p.Predicates, p.DefinitionPredicates, p.DatatypePredicates }
                    .SelectMany(d => d.Values).SelectMany(l => l).Select(pr => pr.Condition)));

        return roots.SelectMany(Leaves).Where(a => a.Kind == IheAssertionKind.Format);
    }

    private static IEnumerable<IheAssertion> Leaves(IheAssertion assertion)
        => assertion.Operands.Count == 0 ? [assertion] : assertion.Operands.SelectMany(Leaves);

    #endregion

    #region Test Methods

    /// <summary>
    /// The walk below found something, so an empty set cannot pass it by vacuity.
    /// </summary>
    [Fact]
    public void TheEmbeddedProfilesCarryFormatPatterns()
        => Assert.NotEmpty(FormatLeaves());

    [Fact]
    public void EveryFormatPatternMatchesInLinearTimeWithNoTimeout()
    {
        foreach (IheAssertion leaf in FormatLeaves())
        {
            Regex pattern = Assert.IsType<Regex>(leaf.Pattern);
            Assert.True(
                pattern.Options.HasFlag(RegexOptions.NonBacktracking),
                $"'{pattern}' is compiled with {pattern.Options}");
            Assert.Equal(Regex.InfiniteMatchTimeout, pattern.MatchTimeout);
            Assert.Equal(leaf.IgnoreCase, pattern.Options.HasFlag(RegexOptions.IgnoreCase));
        }
    }

    #endregion
}
