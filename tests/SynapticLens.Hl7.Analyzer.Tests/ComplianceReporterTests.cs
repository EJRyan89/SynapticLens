using SynapticLens.Hl7.Analyzer.Models;
using SynapticLens.Hl7.Analyzer.Tests.Common;
using SynapticLens.Hl7.Core;

namespace SynapticLens.Hl7.Analyzer.Tests;

/// <summary>
/// Aggregating per-message validation into a pass/fail summary, and naming the devices behind the failures.
/// </summary>
/// <remarks>
/// The severity split is the substance: a Warning is a remark about a message that is otherwise fine, so
/// counting it as a failure would report a conforming device as non-compliant.
/// </remarks>
public class ComplianceReporterTests
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void OnlyAnErrorSeverityViolationFailsAMessage()
    {
        ComplianceSummary summary = new ComplianceReporter().Report(_parser.ParseFile(
            AnalyzerFixtures.Oru("DeviceA", "20240101120000")
            + AnalyzerFixtures.MalformedOru("DeviceBad", "20240101120001")), Targets.ItiCommonV26);

        Assert.Equal(1, summary.Pass);
        Assert.Equal(1, summary.Fail);
        Assert.Equal(2, summary.ViolationsByRule["Required-Segment"]); // missing OBR and OBX
    }

    [Fact]
    public void AWarningAloneDoesNotFailAMessage()
    {
        // Non-standard encoding chars -> Warning only. The message must still pass.
        string warnOnly =
            "MSH|^~\\#|DeviceA|Fac|Recv|RFac|20240101120000||ORU^R01|w1|P|2.5\rPID|1||X\rOBR|1\rOBX|1|NM|HR||72\r";

        ComplianceSummary summary = new ComplianceReporter().Report(_parser.ParseFile(warnOnly), Targets.ItiCommonV26);

        Assert.Equal(1, summary.Pass);
        Assert.Equal(0, summary.Fail);
    }

    [Fact]
    public void ADeviceThatEmittedAFailingMessageIsNamed()
    {
        ComplianceSummary summary = new ComplianceReporter().Report(_parser.ParseFile(
            AnalyzerFixtures.Oru("DeviceA", "20240101120000")
            + AnalyzerFixtures.MalformedOru("DeviceBad", "20240101120001")), Targets.ItiCommonV26);

        Assert.Single(summary.NonCompliantDevices, d => d.StartsWith("DeviceBad", StringComparison.Ordinal));
    }

    #endregion
}
