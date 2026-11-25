using System.Text;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Codecs;

/// <summary>
/// Reads the ACK outcome (MSA-1) from a response message (egress side).
/// </summary>
public static class AckParser
{
    #region Non-Public Data Members

    private static readonly Hl7Parser Parser = new();

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public static AckCode Parse(byte[]? response)
    {
        if (response is null || response.Length == 0)
        {
            return AckCode.NoAck;
        }

        try
        {
            string text = Encoding.UTF8.GetString(response).Trim('\r', '\n', ' ');
            if (string.IsNullOrEmpty(text))
            {
                return AckCode.NoAck;
            }

            ParsedMessage msg = Parser.Parse(text);
            string[]? msa = msg.Segment(Hl7Segments.Msa);
            if (msa is { Length: > 1 })
            {
                return msa[1].ToUpperInvariant() switch
                {
                    Hl7AckCodes.Accept or Hl7AckCodes.AcceptEnhanced => AckCode.AA,
                    Hl7AckCodes.Error or Hl7AckCodes.ErrorEnhanced => AckCode.AE,
                    Hl7AckCodes.Reject or Hl7AckCodes.RejectEnhanced => AckCode.AR,
                    _ => AckCode.NoAck
                };
            }
        }
        catch { /* malformed ACK -> NoAck */ }
        return AckCode.NoAck;
    }

    #endregion
}
