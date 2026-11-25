using SynapticLens.Hl7.Analyzer.Models;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Analyzer;

/// <summary>
/// Aggregates <see cref="Hl7Validator"/> output into an IHE compliance summary.
/// </summary>
public class ComplianceReporter
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Summarises how <paramref name="messages"/> fare against <paramref name="standard"/>.
    /// </summary>
    /// <remarks>
    /// The target is a parameter rather than a constructor dependency, and that is the whole point: this type is
    /// resolved as a singleton, so a validator fixed at construction answered every caller with whatever profile
    /// happened to be the default — which is exactly the bug this signature closes. Building one per call costs
    /// nothing measurable beside validating the set.
    /// </remarks>
    /// <param name="messages">The set to summarise.</param>
    /// <param name="standard">The conformance target; the default target when null.</param>
    /// <param name="includeLocationInDeviceKey">Also include PV1-3 when identifying the sending device.</param>
    public ComplianceSummary Report(
        IReadOnlyList<ParsedMessage> messages, Hl7Standard? standard = null, bool includeLocationInDeviceKey = false)
    {
        Hl7Validator validator = new(standard);
        Dictionary<string, (int pass, int fail)> byType = new(StringComparer.Ordinal);
        Dictionary<string, int> byRule = new(StringComparer.Ordinal);
        HashSet<string> nonCompliantDevices = new(StringComparer.Ordinal);
        int pass = 0;
        int fail = 0;

        foreach (ParsedMessage m in messages)
        {
            IReadOnlyList<ValidationResult> violations = validator.Validate(m);
            bool hasError = violations.Any(v => v.Severity == Severity.Error);

            string type = string.IsNullOrEmpty(m.MsgType) ? "(unknown)" : m.MsgType;
            (int pass, int fail) bucket = byType.GetValueOrDefault(type);
            if (hasError)
            {
                fail++;
                byType[type] = (bucket.pass, bucket.fail + 1);
                nonCompliantDevices.Add(DeviceTracker.DeviceKey(m, includeLocationInDeviceKey));
            }
            else
            {
                pass++;
                byType[type] = (bucket.pass + 1, bucket.fail);
            }

            foreach (ValidationResult v in violations)
            {
                byRule[v.RuleName] = byRule.GetValueOrDefault(v.RuleName) + 1;
            }
        }

        return new ComplianceSummary(
            pass,
            fail,
            byType.ToDictionary(kv => kv.Key, kv => new TypeCompliance(kv.Value.pass, kv.Value.fail)),
            byRule,
            [.. nonCompliantDevices]);
    }

    #endregion
}
