using System.Text;

namespace SynapticLens.Hl7.Core.Tests.Common;

internal static class CodecTestHelpers
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public static byte[] Bytes(string s)
        => Encoding.UTF8.GetBytes(s);

    public static string Text(byte[] b)
        => Encoding.UTF8.GetString(b);

    /// <summary>
    /// A parseable ACK message carrying <paramref name="code"/> in MSA-1.
    /// </summary>
    public static byte[] Ack(string code)
        => Bytes($"MSH|^~\\&|R|F|S|SF|20240101||ACK|1|P|2.5\rMSA|{code}|MSG1\r");

    #endregion
}
