namespace SynapticLens.Core.Refusals;

/// <summary>
/// The request is well formed, but what it acts on is not in a state that allows it — a stream with no schedule,
/// or one that is still running.
/// </summary>
/// <remarks>
/// Distinct from <see cref="InvalidRequestRefusal"/> because the same request can succeed later unchanged, once
/// the state moves; the message should say what would move it.
/// </remarks>
public sealed class InvalidStateRefusal : RefusalException
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Creates a refusal named by <paramref name="kind"/>, carrying <paramref name="message"/>, which should say
    /// what would allow the request.
    /// </summary>
    /// <param name="kind">The stable token naming this refusal.</param>
    /// <param name="message">The sentence written for whoever asked.</param>
    /// <param name="parameters">What varies about this refusal — often the state that blocked it.</param>
    public InvalidStateRefusal(string kind, string message, IReadOnlyDictionary<string, string>? parameters = null)
        : base(kind, message, parameters)
    {
    }

    #endregion
}
