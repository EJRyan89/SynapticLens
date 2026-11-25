namespace SynapticLens.Hl7.Analyzer.Tests.Common;

/// <summary>
/// Message fixtures shared by this project's tests.
/// </summary>
/// <remarks>
/// Here rather than copied into each class because four classes now analyse the same shape of traffic, and a
/// per-class copy is what lets one drift into testing a subtly different message than its neighbours. Test code
/// prefers explicitness over DRY in general; a fixture every class in the project builds identically is the case
/// that rule is not about.
/// </remarks>
public static class AnalyzerFixtures
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// A conforming ORU^R01 (PID/OBR/OBX present) from <paramref name="device"/> at <paramref name="ts"/>.
    /// </summary>
    public static string Oru(string device, string ts)
        => $"MSH|^~\\&|{device}|Fac|Recv|RFac|{ts}||ORU^R01|{device}{ts}|P|2.5\rPID|1||X^^^MRN\rOBR|1\rOBX|1|NM|HR||72\r";

    /// <summary>
    /// An ORU missing OBR and OBX, so it carries two Error-severity Required-Segment violations.
    /// </summary>
    public static string MalformedOru(string device, string ts)
        => $"MSH|^~\\&|{device}|Fac|Recv|RFac|{ts}||ORU^R01|{device}{ts}|P|2.5\rPID|1||Y\r";

    #endregion
}
