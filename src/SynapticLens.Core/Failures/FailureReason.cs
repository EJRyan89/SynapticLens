namespace SynapticLens.Core.Failures;

/// <summary>
/// Why a stream or a receiver last failed, as it is published on its descriptor: named where this application
/// wrote the sentence, and as written where something else did.
/// </summary>
/// <remarks>
/// <para>
/// The same three members a problem body carries — <c>kind</c>, <c>params</c> and <c>detail</c> — so a client
/// composes a sentence from a failed request and from a failed stream the same way. The difference is only the
/// road: a problem body answers a request, while this is held on the descriptor and read back from the listing,
/// which is what lets the reason survive a refresh.
/// </para>
/// <para>
/// <b><see cref="Kind"/> is null for text this application did not write</b> — an operating-system socket error, a
/// fault in a worker — and <see cref="Detail"/> is then the only thing to show. That is not a gap to be closed:
/// the operating system's text is already in the reader's language.
/// </para>
/// </remarks>
/// <param name="Kind">The token naming the failure, or null when it is not one this application names.</param>
/// <param name="Params">What varies about the failure, for a renderer to interpolate. Empty when there is nothing.</param>
/// <param name="Detail">
/// The failure's own message: the English fallback for a named failure, and the whole of an unnamed one.
/// </param>
public sealed record FailureReason(string? Kind, IReadOnlyDictionary<string, string> Params, string Detail)
{
    #region Non-Public Data Members

    /// <summary>
    /// The one instance handed to every unnamed reason, so the common case allocates no dictionary.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> NoParams = new Dictionary<string, string>(0);

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// The reason <paramref name="failure"/> describes.
    /// </summary>
    /// <param name="failure">What went wrong.</param>
    /// <returns>Its kind and parameters when it names itself, and its message either way.</returns>
    public static FailureReason Of(Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        return failure is INamedFailure named
            ? new FailureReason(named.Kind, named.Parameters, failure.Message)
            : new FailureReason(null, NoParams, failure.Message);
    }

    #endregion
}
