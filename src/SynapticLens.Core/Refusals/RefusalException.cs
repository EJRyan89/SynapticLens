using SynapticLens.Core.Failures;

namespace SynapticLens.Core.Refusals;

/// <summary>
/// A request the system will not act on, named by a <see cref="Kind"/> and explained in a sentence written for
/// the person who made it.
/// </summary>
/// <remarks>
/// <para>
/// A refusal is caller content meeting a rule — an unknown id, a stream in the wrong state, a spec naming
/// something that cannot be generated — never a fault. Its <see cref="Exception.Message"/> is shown to a user
/// verbatim, which is the whole reason these are their own types: a built-in exception's message is written for
/// whoever wrote the call, and the same built-in types are raised by genuine faults whose text must not reach a
/// user at all. Only a refusal is trusted to speak.
/// </para>
/// <para>
/// <b>The message is English, so it cannot be the only thing that reaches a reader.</b> <see cref="Kind"/> names
/// the refusal and <see cref="Parameters"/> carries what varies about it, so whoever renders it can compose the
/// sentence in the reader's language — the same division <c>TargetWarning</c> makes on the success path. The
/// message stays because it is the only thing that can be shown for a kind nothing has been written for yet.
/// </para>
/// <para>
/// The three subtypes say what kind of refusal it is and nothing about transport. How a kind is answered — an
/// HTTP status, say — belongs to the host that answers it, so this library stays protocol-agnostic.
/// </para>
/// </remarks>
public abstract class RefusalException : Exception, INamedFailure
{
    #region Non-Public Data Members

    /// <summary>
    /// The one instance handed to every refusal carrying nothing, so the common case allocates no dictionary.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> EmptyParameters =
        new Dictionary<string, string>(0);

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Creates a refusal named by <paramref name="kind"/>, carrying <paramref name="message"/>, which is shown
    /// to the user as written when nothing can name <paramref name="kind"/> in their language.
    /// </summary>
    /// <param name="kind">The stable token naming this refusal; see <see cref="Kind"/>.</param>
    /// <param name="message">The sentence written for whoever asked.</param>
    /// <param name="parameters">What varies about this refusal; null means none.</param>
    protected RefusalException(string kind, string message, IReadOnlyDictionary<string, string>? parameters = null)
        : base(message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        Kind = kind;
        Parameters = parameters ?? EmptyParameters;
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// The stable token naming this refusal, for a renderer to compose a sentence from.
    /// </summary>
    /// <remarks>
    /// A <see cref="string"/> rather than an enum, and deliberately: this library is protocol-agnostic and knows
    /// nothing of HL7, so a vocabulary naming templates and streams cannot live here. Each domain names its own
    /// refusals in a constants class of its own, and the host that answers them owns the wire vocabulary —
    /// where a test holds the two in step.
    /// </remarks>
    public string Kind { get; }

    /// <summary>
    /// What varies about this refusal — the id that was not found, the state that blocked it — for a renderer to
    /// interpolate into its own sentence. Empty when the kind says everything.
    /// </summary>
    /// <remarks>
    /// Values are strings because that is what a rendered sentence interpolates, and because it keeps the wire
    /// contract a plain map a consumer can read without casting. A consumer needing a number converts one.
    /// </remarks>
    public IReadOnlyDictionary<string, string> Parameters { get; }

    #endregion
}
