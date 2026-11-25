using System.Text.RegularExpressions;
using SynapticLens.Architecture.Tests.Common;

namespace SynapticLens.Architecture.Tests;

/// <summary>
/// One in-memory <see cref="Core.Net.ITransportChannel"/> for the unit suites, plus the conformance suite's own.
/// </summary>
/// <remarks>
/// Three of these grew independently — <c>ScriptedChannel</c>, <c>WireChannel</c> and <c>InertChannel</c> — and
/// they were the same class: the second was the first without its blocking option, the third was the first with
/// an empty queue. The shared one lives in <c>SynapticLens.TestSupport</c>.
/// <para>
/// The conformance suite keeps its own on purpose. <c>SuiteRulesTests.TheSuiteDoesNotBorrowFixturesFromTheUnitSuites</c>
/// exists because a change made for an unrelated test must not silently move the compliance evidence, and a
/// shared support project is that same risk under another name — it would pass that rule only because the rule
/// matches the literal string <c>.Tests</c>. So the duplication is deliberate, and naming it here is what keeps
/// it deliberate rather than letting someone "tidy it up" later.
/// </para>
/// </remarks>
public partial class OneInMemoryChannelTests
{
    #region Non-Public Data Members

    // Keyed on the *path*, not the file name. Exempting "ScriptedChannel.cs" alone would let a second copy under
    // that name reappear in any project and pass — which is precisely the duplication this rule exists to stop.
    private static readonly string[][] MayDeclareOne =
    [
        ["SynapticLens.TestSupport", "ScriptedChannel.cs"],                // the shared one-sided channel
        // The shared *duplex* channel, and not a fourth copy of the one above: ScriptedChannel is deliberately
        // one-sided (scripted inbound, recorded outbound), which is right for asserting what a sender produced
        // and useless for a receiver, which must read a message and write an acknowledgement back to the peer
        // that sent it. Two shapes, both needed, neither collapsible into the other.
        ["SynapticLens.TestSupport", "DuplexChannel.cs"],
        ["SynapticLens.Conformance.Tests", "Common", "WireChannel.cs"],   // deliberately not shared (see remarks)
    ];

    #endregion

    #region Non-Public Properties/Methods

    // A type declaring the interface, not a mention of it in a parameter or a doc comment.
    [GeneratedRegex(@"(?:class|record|struct)\s+\w+\s*:\s*[\w\s,.]*\bITransportChannel\b")]
    private static partial Regex DeclaresTheInterface();

    private static bool IsAllowed(string file)
        => MayDeclareOne.Any(parts => file.EndsWith(Path.Combine(parts), StringComparison.Ordinal));

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void OnlyTheSharedChannelAndTheConformanceSuitesOwnImplementIt()
    {
        string[] offenders =
        [
            .. SourceTree.TestFiles()
                .Where(f => !IsAllowed(f))
                .Where(f => DeclaresTheInterface().IsMatch(File.ReadAllText(f)))
                .Select(f => Path.GetFileName(f))
                .Order(StringComparer.Ordinal),
        ];

        Assert.Empty(offenders);
    }

    #endregion
}
