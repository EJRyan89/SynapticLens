using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SynapticLens.Architecture.Tests.Common;

namespace SynapticLens.Architecture.Tests;

/// <summary>
/// A test's expected HL7 vocabulary is written as a literal, never read from the constant production uses.
/// </summary>
/// <remarks>
/// <c>Assert.Equal(Hl7Segments.Pid, v.Segment)</c> restates production: were <c>Hl7Segments.Pid</c> ever
/// <c>"PDI"</c>, both sides would agree and the test would pass. <c>Assert.Equal("PID", v.Segment)</c> is an
/// independent oracle and fails. So the <em>expected</em> argument — the first, in xUnit — may not be a member of
/// the three vocabulary classes.
/// <para>
/// Rule and warning <em>ids</em> are the stated exception in <c>coding-guidelines.md</c>: where the constant's exact
/// string is itself the contract, asserting against its identity is the point. Those live in other classes, so
/// naming these three is the whole of the exception.
/// </para>
/// </remarks>
public class AssertionsUseLiteralOraclesTests
{
    #region Non-Public Data Members

    private static readonly HashSet<string> Vocabulary = ["Hl7Segments", "Hl7AckCodes", "Hl7MessageTypes"];

    /// <summary>
    /// The xUnit assertions whose first argument is the expected value.
    /// </summary>
    private static readonly HashSet<string> ExpectedFirst =
        ["Equal", "NotEqual", "StrictEqual", "Contains", "DoesNotContain", "StartsWith", "EndsWith"];

    #endregion

    #region Non-Public Properties/Methods

    private static string? RightmostName(ExpressionSyntax expression)
        => expression switch
        {
            IdentifierNameSyntax identifier => identifier.Identifier.Text,
            MemberAccessExpressionSyntax access => access.Name.Identifier.Text,
            _ => null,
        };

    private static bool IsExpectedFirstAssertion(InvocationExpressionSyntax invocation)
        => invocation.Expression is MemberAccessExpressionSyntax access
            && RightmostName(access.Expression) == "Assert"
            && ExpectedFirst.Contains(access.Name.Identifier.Text);

    private static bool IsVocabularyConstant(ExpressionSyntax expression)
        => expression is MemberAccessExpressionSyntax access
            && RightmostName(access.Expression) is { } owner
            && Vocabulary.Contains(owner);

    private static IEnumerable<string> Offenders(IEnumerable<SyntaxTree> trees)
        => trees
            .SelectMany(tree => tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
            .Where(invocation => IsExpectedFirstAssertion(invocation)
                && invocation.ArgumentList.Arguments.Count > 0
                && IsVocabularyConstant(invocation.ArgumentList.Arguments[0].Expression))
            .Select(invocation => SourceSyntax.Describe(invocation.ArgumentList.Arguments[0].GetFirstToken()));

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void AnExpectedHl7NameIsALiteral()
        => SourceSyntax.AssertNone(
            Offenders(SourceSyntax.TestTrees()),
            "Write the expected HL7 name as a literal (\"PID\"), not the constant production reads");

    #endregion
}
