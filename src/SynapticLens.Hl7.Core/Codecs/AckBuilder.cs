using System.Globalization;
using System.Text;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Codecs;

/// <summary>
/// Builds an HL7 ACK for a received message (ingress side), echoing MSH-10 and swapping routing.
/// </summary>
public static class AckBuilder
{
    #region Non-Public Data Members

    /// <summary>
    /// MSH-15 values that request an accept acknowledgement — HL7 Table 0155, minus "never".
    /// </summary>
    private static readonly string[] AcceptAckRequested =
        [Hl7AckConditions.Always, Hl7AckConditions.ErrorReject, Hl7AckConditions.Successful];

    private const string AckStructure = "ACK";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The acknowledgement class the sender asked for. HL7 v2 distinguishes the <em>accept</em> (commit)
    /// acknowledgement, requested through MSH-15, from the <em>application</em> acknowledgement requested through
    /// MSH-16; they carry different code sets. IHE PCD uses the first — PCD-01 values MSH-15 <c>AL</c> and MSH-16
    /// <c>NE</c>, and the profile's reference acknowledgement answers it with <c>CA</c>.
    /// <para>
    /// A message that requests neither is in original acknowledgement mode, and is answered with the application
    /// codes as before. That is what keeps this change confined to peers that asked for enhanced mode.
    /// </para>
    /// </summary>
    private static bool WantsAcceptAcknowledgement(string[]? msh)
        => msh is { Length: > 15 }
            && AcceptAckRequested.Contains(msh[15], StringComparer.Ordinal);

    /// <summary>
    /// The raw value of an acknowledgement-condition field (MSH-15 or MSH-16), or empty when it is absent.
    /// </summary>
    private static string AckCondition(string[]? msh, int field)
        => msh is not null && field < msh.Length ? msh[field] : string.Empty;

    /// <summary>
    /// MSH-9 for the acknowledgement: <c>ACK^&lt;trigger&gt;^ACK</c>, naming the event it answers. The trigger is
    /// the inbound MSH-9's second component, so an acknowledgement of <c>ORU^R01^ORU_R01</c> is
    /// <c>ACK^R01^ACK</c> — the form the published profile carries and the one its reference message uses.
    /// </summary>
    private static string AckMessageType(string inboundType, EncodingChars encoding)
    {
        string[] parts = inboundType.Split(encoding.Component);
        return parts.Length > 1 && parts[1].Length > 0
            ? string.Join(encoding.Component, AckStructure, parts[1], AckStructure)
            : AckStructure;
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// Whether an acknowledgement should be sent for <paramref name="inbound"/>. The receiver stays silent only
    /// when the sender requested none of any kind: an accept type (MSH-15) of <c>NE</c> together with an
    /// application type (MSH-16) that is <c>NE</c> or absent. Original mode (no MSH-15) and any request for an
    /// accept or application acknowledgement are all answered as before.
    /// </summary>
    public static bool ShouldAcknowledge(ParsedMessage inbound)
    {
        string[]? msh = inbound.Segment(Hl7Segments.Msh);
        bool acceptNever = string.Equals(AckCondition(msh, 15), Hl7AckConditions.Never, StringComparison.Ordinal);
        string application = AckCondition(msh, 16);
        bool applicationNone = application.Length == 0
            || string.Equals(application, Hl7AckConditions.Never, StringComparison.Ordinal);
        return !(acceptNever && applicationNone);
    }

    public static byte[] Build(ParsedMessage inbound, AckCode code)
    {
        string[]? msh = inbound.Segment(Hl7Segments.Msh);
        EncodingChars encoding = inbound.Encoding;
        char fs = encoding.Field;

        string Field(int n)
            => msh is not null && n < msh.Length ? msh[n] : string.Empty;

        string sendingApp = Field(3);
        string sendingFac = Field(4);
        string receivingApp = Field(5);
        string receivingFac = Field(6);
        string controlId = Field(10);
        string processingId = msh is { Length: > 11 } ? msh[11] : "P";
        // Echo the inbound version; fall back to the baseline standard rather than a bare literal.
        string version = msh is { Length: > 12 } ? msh[12] : Hl7Standard.Default.VersionWireValue;
        string encodingCharacters = msh is { Length: > 2 } ? msh[2] : EncodingChars.DefaultEncodingCharacters;
        string now = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        string ackCtrl = Guid.NewGuid().ToString("N")[..16];

        bool commit = WantsAcceptAcknowledgement(msh);
        string ackText = (code, commit) switch
        {
            (AckCode.AE, false) => Hl7AckCodes.Error,
            (AckCode.AE, true) => Hl7AckCodes.ErrorEnhanced,
            (AckCode.AR, false) => Hl7AckCodes.Reject,
            (AckCode.AR, true) => Hl7AckCodes.RejectEnhanced,
            (_, true) => Hl7AckCodes.AcceptEnhanced,
            _ => Hl7AckCodes.Accept,
        };

        // Swap sender/receiver so the ACK routes back to the originator. MSH-15/16 decline acknowledgement of the
        // acknowledgement itself, which is what the profile's reference message does; they are emitted only in
        // enhanced mode, so an original-mode peer sees the same bytes it always has.
        string[] mshFields =
        [
            Hl7Segments.Msh, encodingCharacters, receivingApp, receivingFac, sendingApp, sendingFac,
            now, string.Empty, AckMessageType(Field(9), encoding), ackCtrl, processingId, version,
        ];
        string mshLine = string.Join(fs, commit
            ? [.. mshFields, string.Empty, string.Empty, Hl7AckConditions.Never, Hl7AckConditions.Never]
            : mshFields);
        string msaLine = string.Join(fs, Hl7Segments.Msa, ackText, controlId);

        return Encoding.UTF8.GetBytes(mshLine + "\r" + msaLine + "\r");
    }

    #endregion
}
