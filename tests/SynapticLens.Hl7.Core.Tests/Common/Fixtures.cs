namespace SynapticLens.Hl7.Core.Tests.Common;

internal static class Fixtures
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    // Valid ADT^A01 with required EVN/PID/PV1.
    public const string ValidAdt =
        "MSH|^~\\&|SendApp|SendFac|RecvApp|RecvFac|20240101120000||ADT^A01|MSG00001|P|2.5\r" +
        "EVN|A01|20240101120000\r" +
        "PID|1||12345^^^MRN||Doe^John\r" +
        "PV1|1|I|WARD^101^A\r";

    // Missing PV1 (required for A01) and an invalid MSH-7 timestamp.
    public const string InvalidAdt =
        "MSH|^~\\&|SendApp|SendFac|RecvApp|RecvFac|NOTADATE||ADT^A01|MSG00002|P|2.5\r" +
        "EVN|A01|20240101120000\r" +
        "PID|1||67890^^^MRN||Roe^Jane\r";

    // Two messages from two devices, for multi-message split + device-tracking tests.
    public const string TwoDevices =
        "MSH|^~\\&|DeviceA|FacA|Recv|Fac|20240101120000||ORU^R01|A1|P|2.5\r" +
        "PID|1||A^^^MRN\r" +
        "OBR|1\r" +
        "OBX|1|NM|HR||72\r" +
        "MSH|^~\\&|DeviceB|FacB|Recv|Fac|20240101120010||ORU^R01|B1|P|2.5\r" +
        "PID|1||B^^^MRN\r" +
        "OBR|1\r" +
        "OBX|1|NM|HR||80\r";

    #endregion
}
