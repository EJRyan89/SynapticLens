namespace SynapticLens.Hl7.Core;

/// <summary>
/// HL7 v2 segment identifiers (the 3-char ids that address segments). These are fixed by the
/// standard, so they are compile-time constants — unlike field positions, which are expected to become
/// configurable and should therefore be modeled as data, not consts.
/// </summary>
public static class Hl7Segments
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// The prefix HL7 reserves for locally defined segments.
    /// </summary>
    /// <remarks>
    /// v2.6 §2.5.2: "All segment ID codes beginning with the letter Z are reserved for locally defined segments.
    /// No such codes will be defined within the HL7 Standard." Reserved by HL7, which is not the same as unused
    /// by a profile: IHE PAM defines and places <c>ZBE</c>, so a Z id is local only to a target that does not.
    /// </remarks>
    public const string LocalPrefix = "Z";

    /// <summary>
    /// Message Header.
    /// </summary>
    public const string Msh = "MSH";

    /// <summary>
    /// Message Acknowledgment.
    /// </summary>
    public const string Msa = "MSA";

    /// <summary>
    /// Software Segment. Named because IHE PCD [PCD-01] marks it not supported, not because we emit it.
    /// </summary>
    public const string Sft = "SFT";

    /// <summary>
    /// Additional Demographics. Named because IHE PCD [PCD-01] marks it not supported, not because we emit it.
    /// </summary>
    public const string Pd1 = "PD1";

    /// <summary>
    /// Event Type.
    /// </summary>
    public const string Evn = "EVN";

    /// <summary>
    /// Patient Identification.
    /// </summary>
    public const string Pid = "PID";

    /// <summary>
    /// Patient Visit.
    /// </summary>
    public const string Pv1 = "PV1";

    /// <summary>
    /// Merge Patient Information.
    /// </summary>
    public const string Mrg = "MRG";

    /// <summary>
    /// Common Order.
    /// </summary>
    public const string Orc = "ORC";

    /// <summary>
    /// Observation Request.
    /// </summary>
    public const string Obr = "OBR";

    /// <summary>
    /// Observation/Result.
    /// </summary>
    public const string Obx = "OBX";

    /// <summary>
    /// Pharmacy/Treatment Give.
    /// </summary>
    public const string Rxg = "RXG";

    /// <summary>
    /// Pharmacy/Treatment Route.
    /// </summary>
    public const string Rxr = "RXR";

    /// <summary>
    /// Transcription Document Header.
    /// </summary>
    public const string Txa = "TXA";

    /// <summary>
    /// Query Parameter Definition.
    /// </summary>
    public const string Qpd = "QPD";

    /// <summary>
    /// Response Control Parameter.
    /// </summary>
    public const string Rcp = "RCP";

    #endregion
}
