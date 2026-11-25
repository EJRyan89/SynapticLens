namespace SynapticLens.Core.Refusals;

/// <summary>
/// The request itself asks for something that cannot be done, and would be refused the same way however often it
/// were repeated.
/// </summary>
/// <remarks>
/// Not sealed: a domain whose refusals of this kind are numerous enough to deserve a name of their own derives
/// from it, as the generator does, without the host needing to learn a new type.
/// </remarks>
public class InvalidRequestRefusal : RefusalException
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Creates a refusal named by <paramref name="kind"/>, carrying <paramref name="message"/>, which should say
    /// what about the request is refused.
    /// </summary>
    /// <param name="kind">The stable token naming this refusal.</param>
    /// <param name="message">The sentence written for whoever asked.</param>
    /// <param name="parameters">What varies about this refusal; null means the kind says everything.</param>
    public InvalidRequestRefusal(
        string kind, string message, IReadOnlyDictionary<string, string>? parameters = null)
        : base(kind, message, parameters)
    {
    }

    #endregion
}
