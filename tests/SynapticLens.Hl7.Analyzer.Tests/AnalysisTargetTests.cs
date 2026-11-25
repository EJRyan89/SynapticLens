using SynapticLens.Hl7.Analyzer.Models;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Analyzer.Tests;

/// <summary>
/// Compliance is measured against the conformance target the caller asked about.
/// </summary>
/// <remarks>
/// It was not. <c>ComplianceReporter</c> took its validator from its constructor and defaulted to
/// <c>new Hl7Validator()</c>, and both it and <c>StreamAnalyzer</c> are DI singletons — so the target was fixed
/// at start-up while the question varies per request. Analysing a DEC capture reported violations counted against
/// v2.6 + the ITI common layer, quietly, and the summary looked entirely plausible.
/// <para>
/// A unit suite rather than the conformance suite: nothing outside this repo mandates how a set is summarised.
/// The rule that decides is on <c>RequirementSource</c>.
/// </para>
/// </remarks>
public class AnalysisTargetTests
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();

    // MSH-3..6 empty; otherwise a valid ADT^A01. Those fields are optional in base v2.5 and required once the
    // IHE ITI common layer applies, so this one message is compliant under one target and not under the other —
    // which is what makes a difference in the summary evidence that the target was honoured.
    private const string RoutingLessAdt =
        "MSH|^~\\&|||||20240101120000||ADT^A01|MSG1|P|2.5\rEVN|A01|20240101120000\rPID|1||PATID\rPV1|1|I";

    private static readonly Hl7Standard BaseV25 = new(Hl7Version.V251, []);

    private static readonly Hl7Standard V25WithIhe =
        new(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.ItiCommon)]);

    #endregion

    #region Non-Public Properties/Methods

    private ComplianceSummary ReportUnder(Hl7Standard standard)
        => new StreamAnalyzer()
            .Analyze(_parser.ParseFile(RoutingLessAdt), new AnalysisOptions { Standard = standard })
            .Compliance;

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// The load-bearing one: the same set, asked about under two targets, must summarise differently.
    /// </summary>
    [Fact]
    public void ComplianceIsCountedAgainstTheTargetItWasAskedAbout()
    {
        ComplianceSummary underBase = ReportUnder(BaseV25);
        ComplianceSummary underIhe = ReportUnder(V25WithIhe);

        Assert.Equal(1, underBase.Pass);
        Assert.Equal(0, underBase.Fail);
        Assert.DoesNotContain("MSH-Required", underBase.ViolationsByRule.Keys);

        // MSH-3, 4, 5 and 6 each missing once the ITI layer raises them to required.
        Assert.Equal(0, underIhe.Pass);
        Assert.Equal(1, underIhe.Fail);
        Assert.Equal(4, underIhe.ViolationsByRule["MSH-Required"]);
    }

    /// <summary>
    /// Omitting the target falls back to the default, rather than to no checking at all.
    /// </summary>
    [Fact]
    public void AnalysisWithNoTargetStatedUsesTheDefault()
    {
        ComplianceSummary stated = ReportUnder(Hl7Standard.Default);
        ComplianceSummary unstated = new StreamAnalyzer()
            .Analyze(_parser.ParseFile(RoutingLessAdt), new AnalysisOptions())
            .Compliance;

        Assert.Equal(stated.Fail, unstated.Fail);
        Assert.Equal(stated.ViolationsByRule, unstated.ViolationsByRule);
    }

    /// <summary>
    /// The device behind a failure is named against the same target, not a different one.
    /// </summary>
    /// <remarks>
    /// Worth its own assertion because <c>NonCompliantDevices</c> is populated on the error branch: a summary
    /// that counted violations correctly but attributed them under the old target would still mislead about
    /// which device to go and look at.
    /// </remarks>
    [Fact]
    public void TheDevicesNamedAsNonCompliantFollowTheTarget()
    {
        Assert.Empty(ReportUnder(BaseV25).NonCompliantDevices);
        Assert.Single(ReportUnder(V25WithIhe).NonCompliantDevices);
    }

    #endregion
}
