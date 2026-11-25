namespace SynapticLens.Hl7.Core;

/// <summary>
/// HL7 v2 message-type identifiers (MSH-9, "MessageCode^TriggerEvent"). Standard-defined, so consts.
/// Used as the keys of the validator's required-segment table and by tests.
/// </summary>
public static class Hl7MessageTypes
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public const string AdtA01 = "ADT^A01";
    public const string AdtA02 = "ADT^A02";
    public const string AdtA03 = "ADT^A03";
    public const string AdtA04 = "ADT^A04";
    public const string AdtA05 = "ADT^A05";
    public const string AdtA08 = "ADT^A08";
    public const string AdtA11 = "ADT^A11";
    public const string AdtA12 = "ADT^A12";
    public const string AdtA13 = "ADT^A13";
    public const string AdtA24 = "ADT^A24";
    public const string AdtA28 = "ADT^A28";
    public const string AdtA31 = "ADT^A31";
    public const string AdtA37 = "ADT^A37";
    public const string AdtA40 = "ADT^A40";
    public const string AdtA47 = "ADT^A47";
    public const string OrmO01 = "ORM^O01";
    public const string OruR01 = "ORU^R01";

    /// <summary>
    /// Unsolicited alert observation — IHE PCD ACM's [PCD-04] "Report Alert".
    /// </summary>
    public const string OruR40 = "ORU^R40";

    /// <summary>
    /// Infusion pump event — IHE PCD IPEC's [PCD-10] "Communicate Infusion Pump Event Data".
    /// </summary>
    public const string OruR42 = "ORU^R42";

    /// <summary>
    /// Pharmacy/treatment give — IHE PCD PIV's [PCD-03] "Communicate Infusion Order".
    /// </summary>
    public const string RgvO15 = "RGV^O15";

    public const string MdmT02 = "MDM^T02";
    public const string QbpQ22 = "QBP^Q22";
    public const string QbpQ23 = "QBP^Q23";

    /// <summary>
    /// General acknowledgment message (returned for a received message).
    /// </summary>
    public const string Ack = "ACK";

    #endregion
}
