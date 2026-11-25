using System.Globalization;
using System.Security.Cryptography;

namespace SynapticLens.Core.Timing;

/// <summary>
/// The identifiers one run of a schedule writes into its spanned payloads: <c>&lt;run id&gt;-&lt;send number&gt;</c>,
/// e.g. <c>7K2QXA-1</c>, <c>7K2QXA-2</c>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Unique per send, per run and across runs.</b> The send number counts every send of the run from 1, across
/// loops, so no two sends of one run repeat. The run id is six random base-36 characters drawn per run, because
/// both obvious alternatives repeat: a counter restarts with every stream that starts, and the run's epoch is
/// shared by every stream Start All releases together — against one receiver, either would resend the ids it had
/// already seen.
/// </para>
/// <para>
/// <b>ASCII upper-case alphanumerics and one hyphen, at most twenty characters</b> for any run shorter than 10¹³
/// sends. The characters are none a delimited protocol reserves. Core states the shape as a promise without
/// knowing which field it lands in; the layer that places the span is the one that judges the shape fits there.
/// </para>
/// </remarks>
public sealed class SendIdentifiers
{
    #region Non-Public Data Members

    private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const int RunIdLength = 6;

    private long _sent;

    #endregion

    #region Non-Public Properties/Methods

    private static string DrawRunId()
        => RandomNumberGenerator.GetString(Alphabet, RunIdLength);

    #endregion

    #region Public Interface

    /// <summary>
    /// Starts a run with a newly drawn run id.
    /// </summary>
    public SendIdentifiers()
        => RunId = DrawRunId();

    /// <summary>
    /// The part every identifier of this run shares.
    /// </summary>
    public string RunId { get; }

    /// <summary>
    /// The next send's identifier.
    /// </summary>
    public string Next()
        => string.Create(CultureInfo.InvariantCulture, $"{RunId}-{++_sent}");

    #endregion
}
