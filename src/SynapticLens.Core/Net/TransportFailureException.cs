using SynapticLens.Core.Failures;

namespace SynapticLens.Core.Net;

/// <summary>
/// A transport could not do what it was asked, for a reason this application states in a sentence of its own —
/// and so names, for the sentence to be read in the reader's language.
/// </summary>
/// <remarks>
/// <para>
/// <b>Not a refusal.</b> A refusal is caller content meeting a rule and is answered at once, as a problem body. A
/// transport failure stops a stream or a receiver and is recorded on it, where the listing reads it back — so its
/// name travels on the descriptor, through <see cref="FailureReason"/>, and never through a problem body.
/// </para>
/// <para>
/// An <see cref="IOException"/> because every one of these is the transport failing to reach, bind or secure an
/// endpoint. Where the operating system said why, that exception is the inner one and its text is not lost.
/// </para>
/// </remarks>
public sealed class TransportFailureException : IOException, INamedFailure
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Creates a failure named by <paramref name="kind"/>, carrying <paramref name="message"/> as the sentence
    /// shown when nothing can name <paramref name="kind"/> in the reader's language.
    /// </summary>
    /// <param name="kind">A <see cref="TransportFailureKinds"/> constant.</param>
    /// <param name="message">The English sentence.</param>
    /// <param name="parameters">What varies about this failure; null means none.</param>
    /// <param name="inner">What the operating system or the framework reported, when anything did.</param>
    public TransportFailureException(
        string kind, string message, IReadOnlyDictionary<string, string>? parameters = null, Exception? inner = null)
        : base(message, inner)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        Kind = kind;
        Parameters = parameters ?? new Dictionary<string, string>(0);
    }

    /// <inheritdoc/>
    public string Kind { get; }

    /// <inheritdoc/>
    public IReadOnlyDictionary<string, string> Parameters { get; }

    #endregion
}
