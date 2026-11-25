namespace SynapticLens.Hl7.Core.Codecs;

/// <summary>
/// HL7 Table 0155 acknowledgment condition wire values, governing both MSH-15 (Accept Acknowledgment Type) and
/// MSH-16 (Application Acknowledgment Type): whether — and under what condition — the sender wants that kind of
/// acknowledgement. The values are mandated by HL7 itself, not chosen here.
/// </summary>
public static class Hl7AckConditions
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Always — an acknowledgement of this kind is always requested.
    /// </summary>
    public const string Always = "AL";

    /// <summary>
    /// Never — no acknowledgement of this kind is requested.
    /// </summary>
    public const string Never = "NE";

    /// <summary>
    /// Error/reject conditions only — requested only when the message is in error.
    /// </summary>
    public const string ErrorReject = "ER";

    /// <summary>
    /// Successful completion only — requested only when the message is accepted.
    /// </summary>
    public const string Successful = "SU";

    #endregion
}
