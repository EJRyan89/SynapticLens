namespace SynapticLens.Core.Net;

/// <summary>
/// The limits every transport holds to, in one place so the codec that bounds a stream and the channel that
/// bounds a body cannot disagree.
/// </summary>
/// <remarks>
/// In <c>SynapticLens.Core</c> because both the HL7 framing in <c>Hl7.Core</c> and the HTTP channels here read
/// it, and Core cannot reference Hl7.Core.
/// </remarks>
public static class TransportLimits
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// The largest message, in bytes, an MLLP frame or an HTTP body may carry: 16 MiB. A message past it is
    /// refused rather than truncated or buffered without limit.
    /// </summary>
    public const int MaxMessageBytes = 16 * 1024 * 1024;

    #endregion
}
