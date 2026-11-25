using SynapticLens.Architecture.Tests.Common;

namespace SynapticLens.Architecture.Tests;

/// <summary>
/// Every <c>&lt;summary&gt;</c> spans three lines, with both tags alone on theirs.
/// </summary>
/// <remarks>
/// The convention is in <c>coding-guidelines.md</c>, and no analyzer covers it — which is how a convention that
/// only review enforces drifts. Nothing off the shelf reaches it: Roslyn has no rule for doc-comment tag layout,
/// <c>dotnet format</c> leaves comment
/// internals alone, and StyleCop's documentation family covers presence, ordering, text and punctuation but not
/// placement.
/// <para>
/// <b>Deliberately much simpler than <see cref="MembersSitInTheRightRegionTests"/>.</b> That rule needs a stack
/// because a nested type opens regions of its own, and two throwaway scripts got it wrong before it was written
/// in C#. A doc-comment tag is purely local — one line, no nesting, nothing to remember — so this is a line
/// filter. It lives here rather than in a grep for consistency with its sibling and for a navigable failure
/// message, not because a grep could not manage it.
/// </para>
/// <para>
/// <c>&lt;summary&gt;</c> only. <c>&lt;param&gt;</c> and <c>&lt;returns&gt;</c> are idiomatically one line and
/// the whole repo writes them that way, so gating them would invent a rule rather than enforce one.
/// </para>
/// </remarks>
public class SummaryTagsSitOnTheirOwnLinesTests
{
    #region Non-Public Data Members

    private const string Open = "<summary>";
    private const string Close = "</summary>";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Every line in <paramref name="paths"/> where a summary tag shares its line with anything else.
    /// </summary>
    /// <remarks>
    /// One condition covers all three bad shapes: the one-line <c>&lt;summary&gt;Text&lt;/summary&gt;</c>, an
    /// opening tag with content trailing it, and a closing tag with content ahead of it. Each is "the tag is
    /// not alone on its line".
    /// </remarks>
    private static IEnumerable<string> Offenders(IEnumerable<string> paths)
    {
        foreach (string path in paths)
        {
            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].Trim();
                if (!trimmed.StartsWith("///", StringComparison.Ordinal))
                {
                    continue;
                }

                string content = trimmed[3..].Trim();
                bool hasTag = content.Contains(Open, StringComparison.Ordinal)
                    || content.Contains(Close, StringComparison.Ordinal);

                if (hasTag && content != Open && content != Close)
                {
                    yield return $"{path}:{i + 1}: {trimmed}";
                }
            }
        }
    }

    /// <summary>
    /// Every doc comment in <paramref name="paths"/> that opens a summary more than once.
    /// </summary>
    /// <remarks>
    /// A member documented twice reads as documented once: the compiler takes the first and tooling shows it, so
    /// the second is invisible until someone reads the source. It happens when a member is added above an
    /// existing one and its doc lands on the wrong side of the boundary, which is how <c>ComponentAt</c> came to
    /// have its summary attached to <c>FieldAt</c> and no doc of its own.
    /// <para>
    /// A doc comment is the contiguous run of <c>///</c> lines, so counting resets at the first line that is not
    /// one. Nothing else needs parsing.
    /// </para>
    /// </remarks>
    private static IEnumerable<string> DoublyDocumented(IEnumerable<string> paths)
    {
        foreach (string path in paths)
        {
            string[] lines = File.ReadAllLines(path);
            int opens = 0;
            int start = 0;

            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].Trim();
                if (!trimmed.StartsWith("///", StringComparison.Ordinal))
                {
                    opens = 0;
                    continue;
                }

                if (!trimmed.Contains(Open, StringComparison.Ordinal))
                {
                    continue;
                }

                opens++;
                if (opens == 1)
                {
                    start = i + 1;
                }
                else if (opens == 2)
                {
                    yield return $"{path}:{start}: two summaries on one member";
                }
            }
        }
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void AMemberIsDocumentedOnce()
    {
        string[] offenders =
        [
            .. DoublyDocumented(SourceTree.ProductionFiles().Concat(SourceTree.TestFiles()))
                .Order(StringComparer.Ordinal),
        ];

        Assert.Empty(offenders);
    }

    [Fact]
    public void ASummaryTagIsAloneOnItsLine()
    {
        string[] offenders =
        [
            .. Offenders(SourceTree.ProductionFiles().Concat(SourceTree.TestFiles()))
                .Order(StringComparer.Ordinal),
        ];

        Assert.Empty(offenders);
    }

    #endregion
}
