namespace SynapticLens.Core.Failures;

/// <summary>
/// A failure that names itself, so whoever shows it can compose the sentence in the reader's language rather than
/// showing the English one it was raised with.
/// </summary>
/// <remarks>
/// <para>
/// Two kinds of failure carry a name, and they reach a reader by different roads. A refusal is answered at once,
/// as a problem body. A transport failure is recorded on the stream or receiver it stopped and read back from the
/// listing. What they have in common is only this: a stable token, what varies about it, and an English message
/// kept as the fallback. <see cref="FailureReason.Of"/> reads it from either.
/// </para>
/// <para>
/// <b>Only a sentence this application wrote is named.</b> Text the operating system supplies — a refused
/// connection, an address already in use — is in the reader's language already, so it travels unnamed and is
/// shown as written.
/// </para>
/// </remarks>
public interface INamedFailure
{
    #region Public Interface

    /// <summary>
    /// The stable token naming this failure, for a renderer to compose a sentence from.
    /// </summary>
    string Kind { get; }

    /// <summary>
    /// What varies about this failure, for a renderer to interpolate into its own sentence. Empty when the kind
    /// says everything.
    /// </summary>
    IReadOnlyDictionary<string, string> Parameters { get; }

    #endregion
}
