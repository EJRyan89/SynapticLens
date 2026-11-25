using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SynapticLens.Architecture.Tests.Common;

namespace SynapticLens.Architecture.Tests;

/// <summary>
/// An expression-bodied member puts its <c>=&gt;</c> at the start of the next line, never after the signature.
/// </summary>
/// <remarks>
/// <c>IDE0021</c>–<c>IDE0027</c> decide <em>whether</em> a member is expression-bodied, and no formatter decides
/// where its arrow goes. Signature on one line and <c>    =&gt; impl;</c> on the next keeps every member's name at
/// the same place whatever the body's length, which is the point of making the choice once for every member kind.
/// <para>
/// A member's arrow is an <see cref="ArrowExpressionClauseSyntax"/>; a lambda's and a switch arm's are different
/// nodes, so they are out of scope by construction rather than by a pattern that could miss one.
/// </para>
/// </remarks>
public class ExpressionBodiesBreakBeforeTheArrowTests
{
    #region Non-Public Properties/Methods

    private static IEnumerable<string> Offenders(IEnumerable<SyntaxTree> trees)
        => trees
            .SelectMany(tree => tree.GetRoot().DescendantNodes().OfType<ArrowExpressionClauseSyntax>())
            .Where(arrow => SourceSyntax.LineOf(arrow.ArrowToken)
                == SourceSyntax.LineOf(arrow.ArrowToken.GetPreviousToken()))
            .Select(arrow => SourceSyntax.Describe(arrow.ArrowToken));

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void AnExpressionBodyStartsItsOwnLine()
        => SourceSyntax.AssertNone(
            Offenders(SourceSyntax.ProductionTrees().Concat(SourceSyntax.TestTrees())),
            "Put the => of an expression-bodied member at the start of the next line");

    #endregion
}
