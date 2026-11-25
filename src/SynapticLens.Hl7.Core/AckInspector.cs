using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core;

/// <summary>
/// Checks an acknowledgement against the message it is supposed to be answering.
/// </summary>
/// <remarks>
/// The counterpart to <see cref="Codecs.AckBuilder"/>, which echoes the inbound control id into MSA-2 when *building*
/// an acknowledgement; this is the reading side of the same rule.
/// <para>
/// Deliberately not part of <see cref="Hl7Validator"/>. That validates a message in isolation — its contract is
/// <c>Validate(ParsedMessage)</c> — and correlation needs two: the acknowledgement, and the control id of what
/// was sent. Everything about an ACK that *can* be judged alone (its structure, including the required MSA) is
/// left to the validator, so this class carries only the part that genuinely cannot be.
/// </para>
/// <para>
/// It lives in Hl7.Core rather than in the Simulator that motivated it because the rule is HL7's, not
/// simulation's — and keeping it here is what lets the conformance suite test it directly.
/// </para>
/// </remarks>
public static class AckInspector
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// MSA-2, or null when the acknowledgement has no MSA at all.
    /// </summary>
    /// <remarks>
    /// Absent MSA yields null rather than an empty string so the caller can tell "answered about nothing" from
    /// "has no MSA" — the latter is the validator's finding to report, not this one's, and raising both for one
    /// malformed message would be noise.
    /// </remarks>
    private static string? AcknowledgedControlId(ParsedMessage ack)
    {
        if (!ack.Segments.TryGetValue(Hl7Segments.Msa, out List<string[]>? occurrences)
            || occurrences is not { Count: > 0 })
        {
            return null;
        }

        string[] msa = occurrences[0];
        return msa.Length > 2 ? msa[2] : string.Empty;
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// Reports whether <paramref name="ack"/> names <paramref name="sentControlId"/> in MSA-2.
    /// </summary>
    /// <param name="ack">The acknowledgement received.</param>
    /// <param name="sentControlId">MSH-10 of the message that was sent.</param>
    /// <returns>
    /// One <see cref="ValidationRules.AckControlIdMismatch"/> result when the acknowledgement answers a different
    /// message, otherwise empty. An acknowledgement with no MSA yields nothing here — the validator already
    /// reports the missing segment, and repeating it as a correlation failure would be the same defect twice.
    /// </returns>
    public static IReadOnlyList<ValidationResult> Correlate(ParsedMessage ack, string sentControlId)
    {
        string? acknowledged = AcknowledgedControlId(ack);
        if (acknowledged is null || string.Equals(acknowledged, sentControlId, StringComparison.Ordinal))
        {
            return [];
        }

        return
        [
            new ValidationResult(
                ack.Index,
                Severity.Error,
                ValidationRules.AckControlIdMismatch,
                Hl7Segments.Msa,
                // The correlation is read from the first MSA, which is the only one an acknowledgement has.
                1,
                2,
                $"Acknowledgement names '{acknowledged}' in MSA-2, but the message sent was '{sentControlId}'."),
        ];
    }

    #endregion
}
