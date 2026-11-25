namespace SynapticLens.Hl7.Core.Codecs;

/// <summary>
/// HL7 MSA-1 acknowledgment code wire values: original-mode AA/AE/AR and the enhanced-mode CA/CE/CR aliases
/// that map to the same outcome. The values are mandated by HL7 itself, not chosen here; shared by
/// <see cref="AckParser"/>, <see cref="AckBuilder"/> and tests so producer and consumers cannot drift, and
/// pinned by <c>ContractConstantsTests</c>.
/// </summary>
public static class Hl7AckCodes
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Application Accept.
    /// </summary>
    public const string Accept = "AA";

    /// <summary>
    /// Application Error.
    /// </summary>
    public const string Error = "AE";

    /// <summary>
    /// Application Reject.
    /// </summary>
    public const string Reject = "AR";

    /// <summary>
    /// Enhanced-mode Commit Accept (treated as <see cref="Accept"/>).
    /// </summary>
    public const string AcceptEnhanced = "CA";

    /// <summary>
    /// Enhanced-mode Commit Error (treated as <see cref="Error"/>).
    /// </summary>
    public const string ErrorEnhanced = "CE";

    /// <summary>
    /// Enhanced-mode Commit Reject (treated as <see cref="Reject"/>).
    /// </summary>
    public const string RejectEnhanced = "CR";

    #endregion
}
