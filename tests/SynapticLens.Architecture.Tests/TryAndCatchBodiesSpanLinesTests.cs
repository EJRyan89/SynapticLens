using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SynapticLens.Architecture.Tests.Common;

namespace SynapticLens.Architecture.Tests;

/// <summary>
/// The guarded body and each handler of a <c>try</c> get lines of their own.
/// </summary>
/// <remarks>
/// A handler folded onto one line is the easiest part of an error path to read past, and the error path is where
/// a reader most needs to see what happens. An <em>empty</em> block may stay inline — <c>catch (X) { }</c> has
/// nothing in it to miss.
/// <para>
/// The formatter's only lever, <c>csharp_preserve_single_line_blocks = false</c>, is a blanket rule that would
/// reflow every unrelated single-line block as well, so the rule is stated here instead, about exactly these
/// three blocks.
/// </para>
/// </remarks>
public class TryAndCatchBodiesSpanLinesTests
{
    #region Non-Public Properties/Methods

    private static IEnumerable<BlockSyntax> Blocks(TryStatementSyntax statement)
    {
        yield return statement.Block;

        foreach (CatchClauseSyntax handler in statement.Catches)
        {
            yield return handler.Block;
        }

        if (statement.Finally is not null)
        {
            yield return statement.Finally.Block;
        }
    }

    private static IEnumerable<string> Offenders(IEnumerable<SyntaxTree> trees)
        => trees
            .SelectMany(tree => tree.GetRoot().DescendantNodes().OfType<TryStatementSyntax>())
            .SelectMany(Blocks)
            .Where(block => block.Statements.Count > 0
                && SourceSyntax.LineOf(block.OpenBraceToken) == SourceSyntax.LineOf(block.CloseBraceToken))
            .Select(block => SourceSyntax.Describe(block.OpenBraceToken));

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void ATryBlockWithABodySpansLines()
        => SourceSyntax.AssertNone(
            Offenders(SourceSyntax.ProductionTrees().Concat(SourceSyntax.TestTrees())),
            "Give a non-empty try, catch or finally body lines of its own");

    #endregion
}
